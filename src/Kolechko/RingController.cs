using Avalonia.Threading;

namespace Kolechko;

internal sealed class RingController : IDisposable
{
    private readonly MainWindow window;
    private readonly IRingBackend backend;
    private readonly RingSettings settings;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private DateTime retryAfter;
    private string lastError = "";
    private string saveError = "";
    private string activeStatus = "Подключено · назначения активны";

    public RingController(MainWindow window, IRingBackend backend, RingSettings settings)
    {
        this.window = window;
        this.backend = backend;
        this.settings = settings;
        SyncWindow();
        window.BindingChanged += (button, action) =>
        {
            settings.ChangeBinding(button, action);
            backend.SetBinding(button, action);
            window.SetSlideMode(settings.SlidesMode);
            Save();
            Refresh();
        };
        window.SlideModeChanged += slides =>
        {
            if (settings.SlidesMode == slides) return;
            settings.SelectMode(slides);
            ApplyBindings();
            SyncWindow();
            Save();
            Refresh();
        };
        window.Toggled += enabled =>
        {
            settings.Enabled = enabled;
            retryAfter = DateTime.MinValue;
            if (!enabled) backend.Stop();
            Save();
            Refresh();
        };
        window.ConnectRequested += () => OpenSettings(backend.OpenBluetooth);
        window.PermissionsRequested += () => OpenSettings(backend.RequestPermissions);
        timer.Tick += (_, _) => Refresh();
    }

    public void Start()
    {
        ApplyBindings();
        Refresh();
        timer.Start();
    }

    private void SyncWindow()
    {
        window.SetBindings(settings.Bindings);
        window.SetSlideMode(settings.SlidesMode);
    }

    private void ApplyBindings()
    {
        foreach (var binding in settings.Bindings) backend.SetBinding(binding.Key, binding.Value);
    }

    private void Save()
    {
        try { settings.Save(); saveError = ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { saveError = " Изменения действуют до выхода: настройки записать не удалось."; }
    }

    private void OpenSettings(Action open)
    {
        try { open(); retryAfter = DateTime.MinValue; Refresh(); }
        catch (Exception ex) { Display($"Не удалось открыть системные настройки. {ex.Message}"); }
    }

    private void Display(string status, bool permissions = false) =>
        window.UpdateStatus(status + saveError, settings.Enabled, permissions);

    private void Refresh()
    {
        try
        {
            if (!settings.Enabled) { Display("Управление выключено."); return; }
            if (!backend.Supported) { Display(backend.PermissionHint ?? "Управление недоступно в этом сеансе."); return; }
            if (backend.Running) { Display(activeStatus); return; }
            backend.Stop(); // Release any stale handle after a disconnect.
            if (backend.PermissionHint is { } hint) { Display(hint, true); return; }
            if (DateTime.UtcNow < retryAfter) { Display(lastError); return; }
            int count = backend.ConnectedCount();
            if (count == 0) { Display("Ожидаю JX-11. Включите кольцо или нажмите «Подключить»."); return; }
            if (count != 1) { Display(count < 0 ? "Система не ответила на запрос Bluetooth." : "Найдено несколько JX-11. Оставьте подключённым одно кольцо."); return; }
            if (backend.Start(out lastError))
            {
                activeStatus = string.IsNullOrEmpty(lastError) ? "Подключено · назначения активны" : lastError;
                Display(activeStatus);
            }
            else { retryAfter = DateTime.UtcNow.AddSeconds(5); Display(lastError); }
        }
        catch (Exception ex)
        {
            backend.Stop();
            lastError = $"Не удалось включить управление. {ex.Message}";
            retryAfter = DateTime.UtcNow.AddSeconds(5);
            Display(lastError);
        }
    }

    public void Dispose()
    {
        timer.Stop();
        backend.Dispose();
    }
}
