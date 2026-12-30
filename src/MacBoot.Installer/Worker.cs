using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;
using MacBoot.Core;
using MacBoot.Storage;

namespace MacBoot.Installer;

/// <summary>
/// The side with administrator rights. It creates one installer drive, tells the window how it goes, and ends. After its
/// request, the window can only say "go ahead" once and "stop". If the window disappears, the worker stops too.
/// </summary>
public static partial class Worker
{
    /// <summary>The first command-line argument that turns MacBoot into a worker.</summary>
    public const string Argument = "--create-installer";

    internal const string PipePrefix = "MacBoot-";
    internal const byte Stop = 0;
    internal const byte GoAhead = 1;
    private static readonly TimeSpan ReportInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>Runs the worker. <paramref name="arguments"/> are the ones after <see cref="Argument"/>.</summary>
    [SupportedOSPlatform("windows10.0")]
    public static int Run(IReadOnlyList<string> arguments)
    {
        if (arguments is not [var pipeName] || !PipeName().IsMatch(pipeName))
        {
            return 2;
        }

        // "Anonymous" keeps whoever answers from borrowing this process's administrator rights.
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
        try
        {
            pipe.Connect(TimeSpan.FromSeconds(30));
        }
        catch (Exception error) when (error is TimeoutException or IOException or UnauthorizedAccessException)
        {
            // Without a window there's nobody to tell, and nothing was done yet.
            return 1;
        }

        SleepGuard.StayAwake();
        return Serve(pipe, new InstallerJob().Run) ? 0 : 1;
    }

    /// <summary>Receives the request, does the job and reports to the window. True when the job was finished.</summary>
    internal static bool Serve(Stream window, Action<InstallerRequest, Action, IProgress<BuildProgress>, CancellationToken> job)
    {
        using var stop = new CancellationTokenSource();
        var goAhead = new TaskCompletionSource();
        var reporter = new Reporter(window);
        void Forward(string line) => reporter.Send(new WorkerMessage { Log = line });
        Log.Written += Forward;
        try
        {
            var request = InstallerRequest.Receive(window);
            _ = Task.Factory.StartNew(() => Listen(window, goAhead, stop), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            job(request, AskWindow, reporter, stop.Token);
            return reporter.Send(new WorkerMessage { Outcome = WorkerOutcome.Finished });
        }
        catch (OperationCanceledException)
        {
            reporter.Send(new WorkerMessage { Outcome = WorkerOutcome.Cancelled });
        }
        catch (MacBootException error)
        {
            reporter.Send(new WorkerMessage { Outcome = WorkerOutcome.Failed, Problem = error.Problem, Details = error.InnerException?.ToString() });
        }
        catch (Exception error)
        {
            reporter.Send(new WorkerMessage { Outcome = WorkerOutcome.Failed, Problem = Problems.Unexpected, Details = error.ToString() });
        }
        finally
        {
            Log.Written -= Forward;
        }

        return false;

        void AskWindow()
        {
            reporter.Send(new WorkerMessage { HoldsDrive = true });
            goAhead.Task.Wait(stop.Token);

            // Both words may have come by now, and then "stop" wins.
            stop.Token.ThrowIfCancellationRequested();
        }
    }

    /// <summary>
    /// Everything from the window except "go ahead" means "stop", and so does the window closing its end. Only that ends this
    /// method. The pipe has no buffer, so the window waits until somebody has read what it wrote. If it said "stop" and then
    /// "go ahead" to nobody, it would never hear that the job was cancelled, and both sides would wait forever.
    /// </summary>
    private static void Listen(Stream window, TaskCompletionSource goAhead, CancellationTokenSource stop)
    {
        try
        {
            while (window.ReadByte() is var word and >= 0)
            {
                if (word == GoAhead)
                {
                    goAhead.TrySetResult();
                }
                else
                {
                    StopJob();
                }
            }
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            Log.Write("The window is gone.");
        }

        StopJob();

        void StopJob()
        {
            try
            {
                stop.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The job ended first, so there's nothing left to stop.
            }
        }
    }

    [GeneratedRegex(@"\AMacBoot-[0-9a-f]{32}\z")]
    private static partial Regex PipeName();

    private sealed class Reporter(Stream window) : IProgress<BuildProgress>
    {
        private readonly Lock _lock = new();
        private long _lastReport;
        private BuildStage? _stage;
        private bool _broken;

        /// <summary>Passes on about ten reports a second, and always the first and last of a stage.</summary>
        public void Report(BuildProgress value)
        {
            if (value.Stage == _stage && value.Done != value.Total && Stopwatch.GetElapsedTime(_lastReport) < ReportInterval)
            {
                return;
            }

            (_stage, _lastReport) = (value.Stage, Stopwatch.GetTimestamp());
            Send(new WorkerMessage { Progress = value });
        }

        public bool Send(WorkerMessage message)
        {
            lock (_lock)
            {
                try
                {
                    if (!_broken)
                    {
                        window.Write([.. JsonSerializer.SerializeToUtf8Bytes(message, WorkerJson.Default.WorkerMessage), (byte)'\n']);
                        window.Flush();
                    }
                }
                catch (Exception error) when (error is IOException or ObjectDisposedException)
                {
                    // The window is gone. The other thread notices as well and stops the job.
                    _broken = true;
                }

                return !_broken;
            }
        }
    }
}
