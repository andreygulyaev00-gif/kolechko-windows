using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Kolechko;

// The linked production settings class queries this test assembly's app-data root.
// Neither the installed application nor its settings directory is accessed.
internal static class Environment
{
    public static class SpecialFolder
    {
        public const System.Environment.SpecialFolder LocalApplicationData = System.Environment.SpecialFolder.LocalApplicationData;
    }

    internal static string? DataDirectory { get; set; }

    public static string GetFolderPath(System.Environment.SpecialFolder folder) =>
        folder == SpecialFolder.LocalApplicationData && DataDirectory is not null
            ? DataDirectory : throw new InvalidOperationException("Unexpected test settings path");
}

internal static class ControllerSmoke
{
    private sealed class FakeRing : IRingBackend
    {
        public bool Supported => true;
        public bool Running { get; private set; }
        public string? PermissionHint => null;
        public int ConnectedCount() => 1;
        public int StartCount { get; private set; }
        public (string, string)? LiveChange { get; private set; }
        public Dictionary<string, string> Bindings { get; } = new();
        public bool Disposed { get; private set; }

        public bool Start(out string message)
        {
            message = "";
            StartCount++;
            Running = true;
            return true;
        }

        public void SetBinding(string button, string action)
        {
            Bindings[button] = action;
            if (Running) LiveChange = (button, action);
        }

        public void Stop() => Running = false;
        public void Dispose() { Stop(); Disposed = true; }
        public void OpenBluetooth() => throw new InvalidOperationException("Unexpected Bluetooth settings request");
        public void RequestPermissions() => throw new InvalidOperationException("Unexpected permissions request");
    }

    public static void Check()
    {
        var directory = Directory.CreateTempSubdirectory("kolechko-controller-");
        Environment.DataDirectory = directory.FullName;
        try
        {
            var settingsDir = Directory.CreateDirectory(Path.Combine(directory.FullName, "Kolechko"));
            File.WriteAllText(Path.Combine(settingsDir.FullName, "settings.json"),
                """{"Enabled":true,"Bindings":{"left":"start","right":"next","center":"none","round":"none"}}""");
            CheckLiveRemap();
        }
        finally
        {
            Environment.DataDirectory = null;
            directory.Delete(recursive: true);
        }
    }

    private static void CheckLiveRemap()
    {
        var ring = new FakeRing();
        var window = new MainWindow();
        var settings = RingSettings.Load();
        if (settings.Bindings["left"] != "start" || settings.Bindings["wheelUp"] != "previous" ||
            settings.Bindings["wheelDown"] != "next")
            throw new InvalidOperationException("Upgrading four-button settings must preserve edits and add both wheel defaults.");
        var controller = new RingController(window, ring, settings);
        window.Opened += (_, _) => controller.Start();
        window.Closed += (_, _) => controller.Dispose();
        window.Show();
        try
        {
            var controls = window.GetVisualDescendants().OfType<Control>().ToList();
            var action = controls.OfType<ComboBox>().Single(p =>
                AutomationProperties.GetName(p) == "Действие при коротком нажатии");
            action.SelectedItem = "Последний слайд";
            if (!ring.Running || ring.LiveChange != ("left", "end") || ring.StartCount != 1)
                throw new InvalidOperationException("The connected ring must receive the change without restarting.");

            var part = controls.OfType<ComboBox>().Single(p => AutomationProperties.GetName(p) == "Элемент кольца");
            part.SelectedItem = "Колёсико";
            var wheelDown = controls.OfType<ComboBox>().Single(p => AutomationProperties.GetName(p) == "Прокрутка к себе");
            action.SelectedItem = "Следующий слайд";
            if (ring.LiveChange != ("wheelUp", "next"))
                throw new InvalidOperationException("Away rotation must apply its assignment immediately.");
            wheelDown.SelectedItem = "Предыдущий слайд";
            if (ring.LiveChange != ("wheelDown", "previous") || !ring.Running || ring.StartCount != 1)
                throw new InvalidOperationException("Toward rotation must apply independently without restarting.");

            var slideMode = controls.OfType<RadioButton>().Single(p => AutomationProperties.GetName(p) == "Для слайдов");
            var customMode = controls.OfType<RadioButton>().Single(p => AutomationProperties.GetName(p) == "Свои назначения");
            if (!customMode.IsEffectivelyVisible || customMode.IsChecked != true)
                throw new InvalidOperationException("The visible mode must identify the migrated personal assignments.");
            slideMode.IsChecked = true;
            var slides = RingSettings.Load();
            if (!slides.SlidesMode || ring.Bindings["wheelUp"] != "previous" || ring.Bindings["wheelDown"] != "next" ||
                ring.Bindings["left"] != "previous" || ring.Bindings["right"] != "next" ||
                (string?)wheelDown.SelectedItem != "Следующий слайд" || ring.StartCount != 1)
                throw new InvalidOperationException("Slides mode must immediately apply both arrows and wheel directions.");
            slides.SelectMode(false);
            if (slides.Bindings["wheelDown"] != "previous" || slides.Bindings["left"] != "end")
                throw new InvalidOperationException("The custom assignments must survive saving the slides preset and reopening.");
            customMode.IsChecked = true;
            if (ring.Bindings["left"] != "end" || (string?)wheelDown.SelectedItem != "Предыдущий слайд")
                throw new InvalidOperationException("Returning to custom mode must restore the user's previous assignments.");

            var toggle = controls.OfType<ToggleSwitch>().Single();
            toggle.IsChecked = false;
            var reloaded = RingSettings.Load();
            if (ring.Running || reloaded.Enabled || reloaded.Bindings["left"] != "end" ||
                reloaded.Bindings["wheelUp"] != "next" || reloaded.Bindings["wheelDown"] != "previous")
                throw new InvalidOperationException("Disabling must release the ring and retain the assignment.");
            toggle.IsChecked = true;
            if (!ring.Running) throw new InvalidOperationException("Re-enabling must reacquire the ring.");

            slideMode.IsChecked = true;
            wheelDown.SelectedItem = "Первый слайд";
            var edited = RingSettings.Load();
            if (customMode.IsChecked != true || edited.SlidesMode ||
                ring.Bindings["left"] != "previous" || edited.Bindings["wheelUp"] != "previous" ||
                edited.Bindings["wheelDown"] != "start")
                throw new InvalidOperationException("Editing the preset must use the visible assignments as the base for custom mode.");
        }
        finally { window.Close(); }

        if (!ring.Disposed || ring.Running)
            throw new InvalidOperationException("Closing the window must release the ring backend.");
    }
}
