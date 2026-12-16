using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Rayline;

internal interface IProxyProcess : IDisposable
{
    Task Launch(CancellationToken cancellation);
    bool HasExited { get; }
}

internal sealed class ProxySession(SystemProxy proxy, bool useSystemProxy) : IDisposable
{
    public const int Port = 10808;
    private IProxyProcess? process;
    private ProxySnapshot? settings;
    private bool verified, disposed;
    public bool HasExited => process?.HasExited == true;
    public bool ProxyChanged { get; private set; }
    public bool GuardActive => verified && settings is { Applied: true } && process == null;

    internal bool CheckSystemProxy()
    {
        if (ProxyChanged) return false;
        if (settings is not { } held) return true;
        // A read failure invalidates the displayed guard state without treating
        // the failure itself as a manual change.
        verified = false;
        verified = proxy.Matches(held);
        ProxyChanged = !verified;
        return verified;
    }

    public static async Task<ProxySession> Start(IProxyProcess process, SystemProxy proxy,
                                                bool useSystemProxy, CancellationToken cancellation)
    {
        var session = new ProxySession(proxy, useSystemProxy);
        await session.Launch(process, cancellation, retry: false);
        return session;
    }

    internal async Task<bool> Launch(IProxyProcess child, CancellationToken cancellation, bool retry)
    {
        bool acquired = false;
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (process != null) throw new InvalidOperationException("Proxy process already running.");
            // Keep the original value across unguarded pauses as well as startup.
            if (useSystemProxy) settings ??= new(proxy.Read(), Port, Applied: false);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                timeout.Token.ThrowIfCancellationRequested();
                await child.Launch(timeout.Token);
                timeout.Token.ThrowIfCancellationRequested();
                if (child.HasExited) throw new IOException("Backend exited during startup.");
            }
            catch (Exception error) when (retry && error is (IOException or OperationCanceledException))
            {
                cancellation.ThrowIfCancellationRequested();
                return false;
            }

            // Reuse a guarded snapshot across process replacements. Proxy errors
            // must reach the caller even when the backend itself can be retried.
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!ProxyChanged && settings is { Applied: false } pending)
            {
                if (proxy.TryEnable(Port, pending.Original) is { } result)
                {
                    settings = result;
                    acquired = result.Applied;
                }
                else ProxyChanged = true;
            }
            if (!CheckSystemProxy())
            {
                if (retry) return false;
                throw new InvalidOperationException("Proxy settings changed during startup.");
            }
            timeout.Token.ThrowIfCancellationRequested();
            if (child.HasExited)
            {
                if (retry) return false;
                throw new IOException("Backend exited during startup.");
            }
            process = child;
            return true;
        }
        finally
        {
            if (process != child)
            {
                try { if (acquired) Stop(keepProxy: false); }
                finally { child.Dispose(); }
            }
        }
    }

    internal void Stop(bool keepProxy)
    {
        var previous = process;
        process = null;
        try
        {
            if (settings is { Applied: true } held && !keepProxy)
            {
                verified = false;
                if (!proxy.Restore(held)) ProxyChanged = true;
                settings = held with { Applied = false };
            }
        }
        finally { previous?.Dispose(); }
    }

    public void Dispose()
    {
        disposed = true;
        Stop(keepProxy: false);
    }
}

internal sealed class SingBoxProcess(Backend backend, IReadOnlyList<ProxyProfile> profiles) : IProxyProcess
{
    private readonly SafeFileHandle job = WindowsProcess.CreateJob();
    private readonly Process child = new();
    private IDisposable? binaries;
    public bool HasExited => child.HasExited;

    public async Task Launch(CancellationToken cancellation)
    {
        // Keep both files locked in case the backend loads Cronet lazily.
        binaries = await Task.Run(backend.Verify, cancellation);
        cancellation.ThrowIfCancellationRequested();
        child.StartInfo = backend.StartInfo();
        if (!child.Start()) throw new IOException("Backend startup failed.");
        WindowsProcess.Attach(job, child);
        // Closing the job also unblocks a pipe write if the child stops reading.
        using var onCancel = cancellation.Register(job.Dispose);
        // Drain output without logging server names, links or configuration errors.
        child.BeginErrorReadLine();
        child.BeginOutputReadLine();
        byte[] config = SingBoxConfig.Build(profiles, ProxySession.Port);
        try
        {
            await child.StandardInput.BaseStream.WriteAsync(config, cancellation);
            child.StandardInput.Close();
        }
        finally { CryptographicOperations.ZeroMemory(config); }

        while (!child.HasExited)
        {
            if (WindowsProcess.IsReady(child.Id, ProxySession.Port)) return;
            await Task.Delay(150, cancellation);
        }
        throw new IOException("Backend exited before opening its listener.");
    }

    public void Dispose()
    {
        job.Dispose();
        child.Dispose();
        binaries?.Dispose();
    }
}
