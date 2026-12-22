using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace HolyDeveloper.Core
{
    public static class DevSetup
    {
        public static readonly string[][] VsCodeExtensions =
        {
            new[] { "ms-python.python", "Python" },
            new[] { "ms-python.vscode-pylance", "Pylance" },
            new[] { "dbaeumer.vscode-eslint", "ESLint" },
            new[] { "esbenp.prettier-vscode", "Prettier" },
            new[] { "eamodio.gitlens", "GitLens" },
            new[] { "usernamehw.errorlens", "Error Lens" },
            new[] { "christian-kohler.path-intellisense", "Path Intellisense" },
            new[] { "ritwickdey.LiveServer", "Live Server" },
            new[] { "formulahendry.code-runner", "Code Runner" },
            new[] { "ms-vscode.cpptools", "C/C++" },
            new[] { "ms-dotnettools.csdevkit", "C# Dev Kit" },
            new[] { "redhat.java", "Java" },
            new[] { "golang.go", "Go" },
            new[] { "rust-lang.rust-analyzer", "Rust Analyzer" },
            new[] { "ms-azuretools.vscode-docker", "Docker" },
            new[] { "ms-vscode-remote.remote-wsl", "WSL" },
            new[] { "bradlc.vscode-tailwindcss", "Tailwind CSS" },
            new[] { "anthropic.claude-code", "Claude Code" },
            new[] { "GitHub.copilot", "GitHub Copilot" },
            new[] { "PKief.material-icon-theme", "Material Icon Theme" },
        };

        public static readonly HashSet<string> DefaultExtensions = new HashSet<string>
        { "ms-python.python", "dbaeumer.vscode-eslint", "esbenp.prettier-vscode", "eamodio.gitlens",
          "usernamehw.errorlens", "PKief.material-icon-theme" };

        static readonly TimeSpan Short = TimeSpan.FromMinutes(2), Long = TimeSpan.FromMinutes(20);

        static string GitExe()
        {
            Env.RefreshPath();
            return Env.Which("git.exe") ?? Env.FirstExisting(@"%ProgramFiles%\Git\cmd\git.exe", @"%LOCALAPPDATA%\Programs\Git\cmd\git.exe");
        }

        public static async Task<JobResult> ConfigureGit(string name, string email, bool defaults, JobContext ctx)
        {
            var git = GitExe();
            if (git == null) return JobResult.Fail("Git isn't installed. Tick 'Git' in Apps.");
            ctx.Report("Configuring Git", null, "");
            async Task<bool> G(string a) => (await ProcessRunner.Run(git, "config --global " + a, ctx.Log, null, ctx.Token, Short)).ExitCode == 0;
            bool ok = true;
            if (!string.IsNullOrWhiteSpace(name)) ok &= await G("user.name " + Env.Q(name.Trim()));
            if (!string.IsNullOrWhiteSpace(email)) ok &= await G("user.email " + Env.Q(email.Trim()));
            if (defaults)
            {
                ok &= await G("init.defaultBranch main");
                ok &= await G("core.autocrlf true");
                ok &= await G("core.longpaths true");
                ok &= await G("pull.rebase false");
                ok &= await G("credential.helper manager");
            }
            if (ctx.Token.IsCancellationRequested) return new JobResult(Outcome.Cancelled, "Stopped");
            return ok ? JobResult.Done($"{name} <{email}>") : JobResult.Fail("Some git settings failed (see log)");
        }

        /// <summary>Creates ~/.ssh/id_ed25519 if missing. Result message is the public key.</summary>
        public static async Task<JobResult> CreateSshKey(string email, JobContext ctx)
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
            var key = Path.Combine(dir, "id_ed25519");
            Directory.CreateDirectory(dir);
            if (!File.Exists(key))
            {
                var keygen = Env.FirstExisting(Path.Combine(Environment.SystemDirectory, @"OpenSSH\ssh-keygen.exe"));
                if (keygen == null) { Env.RefreshPath(); keygen = Env.Which("ssh-keygen.exe"); }
                if (keygen == null) return JobResult.Fail("ssh-keygen not found (turn on 'OpenSSH Client' in Windows optional features)");
                var comment = string.IsNullOrWhiteSpace(email) ? Environment.UserName + "@" + Environment.MachineName : email.Trim();
                await ProcessRunner.Run(keygen, $"-t ed25519 -C {Env.Q(comment)} -f {Env.Q(key)} -N \"\"", ctx.Log, null, ctx.Token, Short);
            }
            else ctx.Log("SSH key already exists, keeping it: " + key);
            if (!File.Exists(key + ".pub")) return JobResult.Fail("SSH key was not created");
            var pub = File.ReadAllText(key + ".pub").Trim();
            ctx.Log("Public key: " + pub);
            ctx.Log("Add it at https://github.com/settings/ssh/new");
            return JobResult.Done(pub);
        }

        public static async Task<JobResult> InstallVsCodeExtensions(IList<string> ids, JobContext ctx)
        {
            Env.RefreshPath();
            var code = Env.Which("code.cmd") ?? Env.FirstExisting(@"%LOCALAPPDATA%\Programs\Microsoft VS Code\bin\code.cmd", @"%ProgramFiles%\Microsoft VS Code\bin\code.cmd");
            if (code == null) return JobResult.Fail("VS Code isn't installed. Tick 'Visual Studio Code' in Apps.");
            int failed = 0;
            for (int i = 0; i < ids.Count; i++)
            {
                if (ctx.Token.IsCancellationRequested) return new JobResult(Outcome.Cancelled, "Stopped");
                ctx.Report("Installing extensions", i / (double)ids.Count, ids[i]);
                var r = await ProcessRunner.Cmd($"\"{code}\" --install-extension {ids[i]} --force", ctx.Log, ctx.Token, Long);
                if (r.ExitCode != 0) failed++;
            }
            return failed == 0 ? JobResult.Done($"{ids.Count} extensions") : JobResult.Fail($"{failed} of {ids.Count} failed (see log)");
        }

        public static async Task<JobResult> NpmGlobal(string packages, JobContext ctx)
        {
            Env.RefreshPath();
            if (Env.Which("npm.cmd") == null) return JobResult.Fail("npm not found. Tick 'Node.js' in Apps.");
            var pk = Sanitize(packages);
            if (pk.Length == 0) return JobResult.Fail("No valid package names");
            ctx.Report("npm install -g", null, pk);
            var r = await ProcessRunner.Cmd("npm install -g " + pk, ctx.Log, ctx.Token, Long);
            if (r.Cancelled) return new JobResult(Outcome.Cancelled, "Stopped");
            return r.ExitCode == 0 ? JobResult.Done(pk) : JobResult.Fail("npm failed (see log)");
        }

        public static async Task<JobResult> PipInstall(string packages, JobContext ctx)
        {
            Env.RefreshPath();
            string py = Env.Which("py.exe") != null ? "py" : Env.Which("python.exe") != null ? "python" : null;
            if (py == null) return JobResult.Fail("Python not found. Tick 'Python' in Apps.");
            var pk = Sanitize(packages);
            if (pk.Length == 0) return JobResult.Fail("No valid package names");
            ctx.Report("pip install", null, pk);
            await ProcessRunner.Cmd(py + " -m pip install --upgrade pip", ctx.Log, ctx.Token, Long);
            var r = await ProcessRunner.Cmd(py + " -m pip install --upgrade " + pk, ctx.Log, ctx.Token, Long);
            if (r.Cancelled) return new JobResult(Outcome.Cancelled, "Stopped");
            return r.ExitCode == 0 ? JobResult.Done(pk) : JobResult.Fail("pip failed (see log)");
        }

        // Package names only: nothing the shell would interpret.
        public static string Sanitize(string s)
            => string.Join(" ", (s ?? "").Split(new[] { ' ', ',', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(p => p.All(c => char.IsLetterOrDigit(c) || "@/._-=~[]".IndexOf(c) >= 0)));
    }
}
