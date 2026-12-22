using System;
using System.Threading;

namespace HolyDeveloper.Core
{
    public enum Outcome { Done, Already, Restart, Failed, Skipped, Cancelled }

    public sealed class JobResult
    {
        public Outcome Outcome;
        public string Message;
        public JobResult(Outcome o, string msg = null) { Outcome = o; Message = msg; }
        public static JobResult Done(string m = null) => new JobResult(Outcome.Done, m);
        public static JobResult Fail(string m) => new JobResult(Outcome.Failed, m);
    }

    /// <summary>What a running job can use: its own cancel token, the log, and a progress reporter.</summary>
    public sealed class JobContext
    {
        public CancellationToken Token;
        public Action<string> Log = s => { };
        /// <summary>Reports progress: a phase title, a fraction from 0 to 1 (null while unknown) and a detail line.</summary>
        public Action<string, double?, string> Report = (a, b, c) => { };
        /// <summary>Set when the installer shows a window that needs the user.</summary>
        public Action<string> Attention = s => { };
    }
}
