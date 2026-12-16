using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Rayline;

internal interface IProxyProcess : IDisposable
{
    Task Launch(CancellationToken cancellation);
    bool HasExited { get; }
}

internal sealed class ProxySession : IDisposable
{
    public const int Port = 10808;
    private readonly IProxyProcess process;
    private SystemProxy? ownedProxy;
    private bool disposed;

    private ProxySession(IProxyProcess process) => this.process = process;

    public bool HasExited => process.HasExited;

    public static async Task<ProxySession> Start(IProxyProcess process, SystemProxy proxy,
                                                bool useSystemProxy, CancellationToken cancellation)
    {
        var session = new ProxySession(process);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            await process.Launch(timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            if (useSystemProxy && proxy.Enable(Port)) session.ownedProxy = proxy;
            timeout.Token.ThrowIfCancellationRequested();
            if (process.HasExited) throw new IOException("Backend exited during startup.");
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { ownedProxy?.Restore(); }
        finally { process.Dispose(); }
    }
}

internal sealed class SingBoxProcess(Backend backend, ProxyProfile profile) : IProxyProcess
{
    private readonly SafeFileHandle job = WindowsProcess.CreateJob();
    private readonly Process child = new();
    public bool HasExited => child.HasExited;

    public async Task Launch(CancellationToken cancellation)
    {
        // Keep the verified file locked against replacement through Process.Start.
        using (await Task.Run(backend.Verify, cancellation))
        {
            cancellation.ThrowIfCancellationRequested();
            child.StartInfo = backend.StartInfo();
            if (!child.Start()) throw new IOException("Backend startup failed.");
            WindowsProcess.Attach(job, child);
        }
        // Closing the job also unblocks a pipe write if the child stops reading.
        using var onCancel = cancellation.Register(job.Dispose);
        // Drain output without logging server names, links or configuration errors.
        child.BeginErrorReadLine();
        child.BeginOutputReadLine();
        byte[] config = SingBoxConfig.Build(profile, ProxySession.Port);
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
    }
}
