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
    /// Creates the installer drive. Returns only when the worker said that the drive is finished and checked. Everything
    /// else ends in an exception.
    /// </summary>
    [SupportedOSPlatform("windows10.0")]
    public static async Task RunAsync(InstallerRequest request, IProgress<BuildProgress>? progress, CancellationToken cancel)
    {
        // Only administrators and this user have full access by default, so this also works when somebody else's
        // administrator password was used. Source: https://learn.microsoft.com/windows/win32/ipc/named-pipe-security-and-access-rights
        var name = Worker.PipePrefix + Guid.NewGuid().ToString("N");
        await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var installer = await Task.Run(() => WindowsPath.ForAdministrators(request.Installer), cancel).ConfigureAwait(false);
        using var worker = await Task.Run(() => Start(name), cancel).ConfigureAwait(false);
        await ConnectAsync(pipe, worker).ConfigureAwait(false);
        await FollowAsync(pipe, request with { Installer = installer }, progress, cancel).ConfigureAwait(false);
    }

    /// <summary>Waits until the worker has connected. It does that right away, or it has failed and ends.</summary>
    private static async Task ConnectAsync(NamedPipeServerStream pipe, Process worker)
    {
        using var limit = new CancellationTokenSource(StartLimit);
        var ended = GiveUpWhenItEndsAsync();
        try
        {
            await pipe.WaitForConnectionAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException error)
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

    internal static async Task FollowAsync(Stream worker, InstallerRequest request, IProgress<BuildProgress>? progress, CancellationToken cancel)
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
        await using var registration = cancel.Register(() => AskToStop(worker)).ConfigureAwait(false);
        while (await ReadLineAsync(reader).ConfigureAwait(false) is { } line)
        {
            var message = JsonSerializer.Deserialize(line, WorkerJson.Default.WorkerMessage)!;
            if (message.Log is { } text)
            {
                Log.Write(text);
            }

            if (message.Progress is { } value)
            {
                progress?.Report(value);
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

    private static void AskToStop(Stream worker)
    {
        try
        {
            worker.WriteByte(0);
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
