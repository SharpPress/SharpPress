using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SharpPress.Services.Updates
{
    public static class Supervisor
    {
        public const string ChildVariable = "SHARPPRESS_CHILD";
        public const string SwitchVariable = "SHARPPRESS_SUPERVISOR";
        public const int MaxFailures = 2;
        public static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(2);

        public static bool ShouldRun()
            => Environment.GetEnvironmentVariable(ChildVariable) != "1"
                && Environment.GetEnvironmentVariable(SwitchVariable) != "0";

        public static ProcessStartInfo ChildStart(string processPath, string entryAssembly, IReadOnlyList<string> args)
        {
            var start = new ProcessStartInfo(processPath) { UseShellExecute = false };
            var isDotnet = Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
            if (isDotnet)
                start.ArgumentList.Add(entryAssembly);
            foreach (var arg in args)
                start.ArgumentList.Add(arg);
            start.Environment[ChildVariable] = "1";
            return start;
        }

        public enum Decision
        {
            Exit,
            Restart,
            RollBack
        }

        public static Decision Decide(int exitCode, bool stopping, bool pending, bool started, int failures)
        {
            if (stopping)
                return Decision.Exit;
            if (pending && !started)
                return failures + 1 >= MaxFailures ? Decision.RollBack : Decision.Restart;
            return exitCode == UpdateFiles.RestartExitCode ? Decision.Restart : Decision.Exit;
        }

        public static async Task<int> RunAsync(string[] args)
        {
            var baseDir = AppContext.BaseDirectory;
            var start = ChildStart(Environment.ProcessPath ?? "dotnet", Path.Combine(baseDir, "SharpPress.dll"), args);
            var stopping = false;
            Process? child = null;

            void Forward()
            {
                stopping = true;
                var current = child;
                if (current == null || current.HasExited)
                    return;
                if (!OperatingSystem.IsWindows())
                    _ = Kill(current.Id, 15);
            }

            using var term = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context => { context.Cancel = true; Forward(); });
            using var quit = PosixSignalRegistration.Create(PosixSignal.SIGQUIT, context => { context.Cancel = true; Forward(); });
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; stopping = true; };

            var failures = 0;
            while (true)
            {
                child = Process.Start(start);
                if (child == null)
                    return 1;

                var pendingAtStart = File.Exists(UpdateFiles.PendingPath(baseDir));
                var exited = child.WaitForExitAsync();
                if (pendingAtStart)
                {
                    var deadline = DateTime.UtcNow + StartTimeout;
                    while (!exited.IsCompleted && !File.Exists(UpdateFiles.StartedPath(baseDir)) && DateTime.UtcNow < deadline)
                        await Task.WhenAny(exited, Task.Delay(500));

                    if (File.Exists(UpdateFiles.StartedPath(baseDir)))
                    {
                        UpdateFiles.Finish(baseDir);
                        failures = 0;
                        pendingAtStart = false;
                    }
                    else if (!exited.IsCompleted)
                    {
                        Console.Error.WriteLine("SharpPress did not start after the update in time; stopping it.");
                        try
                        {
                            child.Kill(true);
                        }
                        catch (InvalidOperationException ex)
                        {
                            Console.Error.WriteLine(ex.Message);
                        }
                    }
                }

                await exited;
                var code = child.ExitCode;
                var started = File.Exists(UpdateFiles.StartedPath(baseDir));
                if (started)
                {
                    UpdateFiles.Finish(baseDir);
                    pendingAtStart = false;
                }

                var pendingNow = File.Exists(UpdateFiles.PendingPath(baseDir));
                switch (Decide(code, stopping, pendingAtStart && pendingNow, started, failures))
                {
                    case Decision.Exit:
                        return code;
                    case Decision.RollBack:
                        Console.Error.WriteLine("SharpPress could not start after the update; restoring the previous version.");
                        UpdateFiles.RollBack(baseDir, DateTime.UtcNow);
                        failures = 0;
                        break;
                    default:
                        if (pendingAtStart && pendingNow)
                            failures++;
                        break;
                }
            }
        }

        [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
        private static extern int Kill(int pid, int signal);
    }
}
