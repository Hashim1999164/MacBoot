using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text.Json;
using MacBoot.Core;
using MacBoot.Storage;

namespace MacBoot.Installer;

/// <summary>The window's side: starts the worker with administrator rights and follows what it reports.</summary>
public static class WorkerClient
{
    private const int UserSaidNo = 1223; // ERROR_CANCELLED
    private static readonly TimeSpan StartLimit = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Puts the installer on the drive. Returns only when the worker said that the drive is finished and checked. Everything
    /// else ends in an exception.
    /// </summary>
    /// <param name="drive">The drive that the user confirmed. MacBoot must have held on to it since before it asked.</param>
    /// <param name="installer">The package that the user chose.</param>
    /// <param name="progress">Told how far each step is.</param>
    /// <param name="cancel">Asks the worker to stop.</param>
    [SupportedOSPlatform("windows10.0")]
    public static async Task RunAsync(HeldDrive drive, string installer, IProgress<BuildProgress>? progress, CancellationToken cancel)
    {
        var path = await Task.Run(() => WindowsPath.ForAdministrators(installer), cancel).ConfigureAwait(false);
        var pipe = Worker.PipePrefix + Guid.NewGuid().ToString("N");
        await RunAsync(pipe, new InstallerRequest(path, drive.Identity, drive.Facts.VolumeNames), drive.RequireSame, progress, cancel).ConfigureAwait(false);
    }

    [SupportedOSPlatform("windows10.0")]
    internal static async Task RunAsync(string pipeName, InstallerRequest request, Action requireSameDrive, IProgress<BuildProgress>? progress, CancellationToken cancel)
    {
        await using var pipe = AdministratorPipe.Create(pipeName);
        using var worker = await Task.Run(() => Start(pipeName), cancel).ConfigureAwait(false);
        await ConnectAsync(pipe, worker).ConfigureAwait(false);

        // Whoever waits for the user to give permission can stop now. The first number may take a while longer.
        progress?.Report(new BuildProgress(BuildStage.CheckingInstaller, 0, 0));
        await FollowAsync(pipe, request, requireSameDrive, progress, cancel).ConfigureAwait(false);
    }

    /// <summary>Waits until the worker has connected. It does that right away, or it has failed and ends.</summary>
    [SupportedOSPlatform("windows10.0")]
    private static async Task ConnectAsync(NamedPipeServerStream pipe, Process worker)
    {
        using var limit = new CancellationTokenSource(StartLimit);
        var ended = GiveUpWhenItEndsAsync();
        try
        {
            await pipe.WaitForConnectionAsync(limit.Token).ConfigureAwait(false);
            while (!IsWorker(pipe, worker))
            {
                // Security software may look into any pipe, for example. The worker waits until its turn comes.
                Log.Write("Another program connected to MacBoot. It was sent away.");
                pipe.Disconnect();
                await pipe.WaitForConnectionAsync(limit.Token).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is OperationCanceledException or IOException)
        {
            throw new MacBootException(Problems.WorkerStopped, error);
        }
        finally
        {
            await limit.CancelAsync().ConfigureAwait(false);
            await ended.ConfigureAwait(false);
        }

        async Task GiveUpWhenItEndsAsync()
        {
            try
            {
                await worker.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                await limit.CancelAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // It connected, or the time is up.
            }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException)
            {
                Log.Write("Windows doesn't say whether the worker is still running. The time limit decides.");
            }
        }
    }

    /// <summary>What the worker says is believed, so nobody else may say it.</summary>
    [SupportedOSPlatform("windows10.0")]
    private static bool IsWorker(NamedPipeServerStream pipe, Process worker)
    {
        try
        {
            if (AdministratorPipe.ClientOf(pipe) is { } client)
            {
                return client == worker.Id;
            }
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            // Windows gave no number for the worker.
        }

        Log.Write("Windows doesn't say which program connected. It has administrator rights, or it couldn't have.");
        return true;
    }

    internal static async Task FollowAsync(Stream worker, InstallerRequest request, Action requireSameDrive, IProgress<BuildProgress>? progress, CancellationToken cancel)
    {
        try
        {
            request.Send(worker);
        }
        catch (IOException error)
        {
            throw new MacBootException(Problems.WorkerStopped, error);
        }

        using var reader = new StreamReader(worker, leaveOpen: true);
        await using var registration = cancel.Register(() => Tell(worker, Worker.Stop)).ConfigureAwait(false);
        while (await ReadLineAsync(reader).ConfigureAwait(false) is { } line)
        {
            var message = Parse(line);
            if (message.Log is { } text)
            {
                Log.Write(text);
            }

            if (message.Progress is { } value)
            {
                progress?.Report(value);
            }

            if (message.HoldsDrive == true)
            {
                // If this fails, the connection ends, and the worker stops before it has done anything.
                requireSameDrive();
                Tell(worker, Worker.GoAhead);
            }

            switch (message.Outcome)
            {
                case WorkerOutcome.Finished:
                    return;
                case WorkerOutcome.Cancelled:
                    throw new OperationCanceledException(cancel);
                case WorkerOutcome.Failed:
                    throw new MacBootException(message.Problem ?? Problems.Unexpected, message.Details is { } details ? new WorkerException(details) : null);
            }
        }

        // No "finished" means not finished, however far it got.
        throw new MacBootException(Problems.WorkerStopped);
    }

    [SupportedOSPlatform("windows10.0")]
    private static Process Start(string pipe)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };

        // Everything else goes through the pipe: a program started this way can only be given about 2,000 characters.
        // Source: https://devblogs.microsoft.com/oldnewthing/20031210-00/?p=41553
        start.ArgumentList.Add(Worker.Argument);
        start.ArgumentList.Add(pipe);
        try
        {
            return Process.Start(start) ?? throw new MacBootException(Problems.WorkerStopped);
        }
        catch (Win32Exception error)
        {
            throw new MacBootException(error.NativeErrorCode == UserSaidNo ? Problems.PermissionDenied : Problems.WorkerStopped, error);
        }
    }

    private static async Task<string?> ReadLineAsync(StreamReader reader)
    {
        try
        {
            return await reader.ReadLineAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // A worker that was killed breaks the connection. That's the same as saying nothing more.
            return null;
        }
    }

    private static WorkerMessage Parse(string line)
    {
        try
        {
            return JsonSerializer.Deserialize(line, WorkerJson.Default.WorkerMessage) ?? throw new JsonException("The message is empty.");
        }
        catch (JsonException error)
        {
            // Most likely, the worker was stopped in the middle of the line.
            throw new MacBootException(Problems.WorkerStopped, error);
        }
    }

    private static void Tell(Stream worker, byte word)
    {
        try
        {
            worker.WriteByte(word);
            worker.Flush();
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            Log.Write("The worker had already ended.");
        }
    }
}

/// <summary>What went wrong inside the worker, as the text it sent.</summary>
public sealed class WorkerException(string details) : Exception("The worker reported a problem.")
{
    public override string ToString() => details;
}
