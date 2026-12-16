using static Rayline.Program;

namespace Rayline;

internal sealed partial class MainWindow
{
    private CancellationTokenSource? probes;
    private bool checkingTunnel;
    private string connectedText = "";
    private ProxyProfile? primary;
    private static string GuardMessage => T("Proxy Guard активен. Нажмите «Отключить» для восстановления.",
                                            "Proxy Guard active. Disconnect to restore proxy settings.");

    private void Toggle()
    {
        if (active != null) { active.Cancel(); return; }
        if (session != null) { Disconnect(); return; }
        if (Selected is not { } entry) return;
        Reveal();
        if (catalog.Backend == null) SelectBackend();
        if (catalog.Backend != null) Connect(entry, automatic: false);
    }

    private void Connect(SavedProfile entry, bool automatic)
    {
        if (catalog.Backend is not { } binary) return;
        var profiles = SingBoxConfig.Group(catalog, entry, preferences.Failover);
        if (SingBoxConfig.RequiresConfirmation(profiles))
        {
            if (automatic)
            {
                status.Text = T("Требуется ручная проверка настроек TLS", "Review TLS settings before connecting");
                return;
            }
            if (!Confirm(T("В выбранной группе есть профиль без TLS или проверки сертификата. Продолжить?",
                           "A selected profile disables TLS or certificate validation. Continue?"))) return;
        }
        bool system = automatic ? preferences.UseSystemProxy : useProxy.Checked;
        if (system && !automatic && !Confirm(T(
            "Временно заменить HTTP/HTTPS-прокси Windows? Автообнаружение и исключения останутся активными. Другие протоколы могут обойти общий прокси.",
            "Temporarily replace Windows HTTP/HTTPS settings? Auto-detection and bypass rules remain active. Other protocols may bypass a previous global proxy."))) return;
        RunAsync(T("Подключение…", "Connecting…"), async token =>
        {
            log.Add(LogEvent.Connecting);
            proxy.Restore();
            var next = new Connection(() => new SingBoxProcess(binary, profiles), proxy, system,
                                      preferences.AutoReconnect, preferences.ProxyGuard);
            try
            {
                await next.Start(token);
                if (!automatic)
                    Save(catalog with
                    {
                        Selected = entry.Id,
                        StartupProfile = preferences.AutoConnect ? entry.Id : null
                    });
            }
            catch
            {
                next.Dispose();
                if (!token.IsCancellationRequested) log.Add(LogEvent.ConnectionFailed);
                throw;
            }
            session = next;
            primary = profiles[0];
            string mode = system ? T("Прокси Windows", "Windows proxy") : T("Локальный прокси", "Local proxy");
            connectedText = mode + "  ·  " + (profiles.Length == 1 ? DisplayName(entry, primary)
                : T($"Автовыбор из {profiles.Length} серверов", $"Failover across {profiles.Length} servers"));
            if (system) log.Add(LogEvent.ProxyEnabled);
            Connected();
        }, refreshAfter: automatic);
    }

    private void Notify(string message)
    {
        if (preferences.Notifications && !closing)
            tray.ShowBalloonTip(3000, "Rayline", message, ToolTipIcon.Info);
    }

    private void Connected()
    {
        status.Text = connectedText;
        monitor.Start();
        log.Add(LogEvent.Connected);
        probes = new CancellationTokenSource();
        if (preferences.VerifyTunnel) CheckTunnel(probes.Token);
        if (preferences.AutoLatency) CheckLatency(primary!, probes.Token);
        Notify(T("Прокси подключён", "Proxy connected"));
    }

    private void CheckConnection()
    {
        if (active != null || session is not { HasExited: true } lost) return;
        monitor.Stop();
        StopProbes();
        log.Add(LogEvent.ConnectionLost);
        RunAsync(T("Связь потеряна", "Connection lost"), async token =>
        {
            bool restored;
            try
            {
                restored = await lost.Reconnect((attempt, delay) =>
                {
                    log.Add(LogEvent.Reconnecting);
                    status.Text = T($"Попытка {attempt} через {delay.TotalSeconds} с",
                                    $"Retry {attempt} in {delay.TotalSeconds} s");
                }, token);
            }
            catch
            {
                if (token.IsCancellationRequested || !lost.GuardActive) Disconnect();
                else ShowGuard();
                throw;
            }
            if (restored) Connected();
            else if (lost.GuardActive) ShowGuard();
            else
            {
                Disconnect();
                status.Text = T("Процесс sing-box завершился", "sing-box exited");
                Notify(status.Text);
            }
        });
    }

    private void ShowGuard()
    {
        log.Add(LogEvent.GuardActive);
        status.Text = GuardMessage;
        Reveal();
        Notify(GuardMessage);
    }

    private void Disconnect()
    {
        monitor.Stop();
        StopProbes();
        var previous = session;
        session = null;
        primary = null;
        connectedText = "";
        try { previous?.Dispose(); }
        catch
        {
            log.Add(LogEvent.ProxyRecoveryFailed);
            throw;
        }
        if (previous != null) log.Add(LogEvent.Disconnected);
        status.Text = T("Отключено", "Disconnected");
    }

    private void StopProbes()
    {
        probes?.Cancel();
        probes?.Dispose();
        probes = null;
        checkingTunnel = false;
        latency.Text = tunnel.Text = "";
    }

    private void VerifyTunnel()
    {
        if (probes == null || checkingTunnel) return;
        var current = probes;
        if (Confirm(T("Отправить HEAD-запрос к https://example.com/ через локальный прокси?",
                      "Send a HEAD request to https://example.com/ through the local proxy?"))
            && current == probes && !checkingTunnel) CheckTunnel(current.Token);
    }

    private async void CheckTunnel(CancellationToken token)
    {
        checkingTunnel = true;
        tunnel.Text = T("Проверка туннеля…", "Verifying tunnel…");
        try
        {
            int? ms = await TunnelProbe.Measure(ProxySession.Port, token);
            if (token.IsCancellationRequested) return;
            log.Add(ms.HasValue ? LogEvent.TunnelVerified : LogEvent.TunnelFailed);
            tunnel.Text = ms.HasValue ? T($"Туннель · {ms} мс", $"Tunnel · {ms} ms")
                                      : T("Нет ответа через туннель", "No response via tunnel");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (IsClientError(ex))
        {
            if (!token.IsCancellationRequested)
            {
                log.Add(LogEvent.TunnelFailed);
                tunnel.Text = T("Ошибка проверки туннеля", "Tunnel check failed");
            }
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                checkingTunnel = false;
                UpdateActions();
            }
        }
    }

    private async void CheckLatency(ProxyProfile profile, CancellationToken token)
    {
        int attempts = 0, responses = 0;
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
            do
            {
                int? ms = await Latency.Measure(profile, token);
                if (token.IsCancellationRequested) return;
                attempts++;
                if (ms.HasValue) responses++;
                string value = ms.HasValue ? $"{ms} ms" : "—";
                latency.Text = T($"Основной TCP · {value} · ответов {responses}/{attempts}",
                                 $"Primary TCP · {value} · replies {responses}/{attempts}");
            }
            while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (IsClientError(ex))
        {
            if (!token.IsCancellationRequested) log.Add(LogEvent.OperationFailed);
        }
    }
}
