using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Kolechko;

internal static class WindowSmoke
{
    [STAThread]
    public static void Main()
    {
        // Without a desktop lifetime, KolechkoApp loads its normal UI theme but
        // never constructs a Bluetooth backend or opens a real window.
        AppBuilder.Configure<KolechkoApp>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions())
            .SetupWithoutStarting();

        var window = new MainWindow();
        window.Show();
        try { CheckInteraction(window); }
        finally { window.Close(); }
        ControllerSmoke.Check();
        WheelDecoderSmoke.Check();
        UpdateSmoke.Check();
        Console.WriteLine("Desktop window smoke test passed.");
    }

    private static void CheckInteraction(MainWindow window)
    {
        var bindings = new List<(string, string)>();
        var toggles = new List<bool>();
        var modes = new List<bool>();
        int connects = 0, permissions = 0;
        window.BindingChanged += (id, action) => bindings.Add((id, action));
        window.SlideModeChanged += modes.Add;
        window.Toggled += toggles.Add;
        window.ConnectRequested += () => connects++;
        window.PermissionsRequested += () => permissions++;

        var controls = window.GetVisualDescendants().OfType<Control>().ToList();
        var buttons = controls.OfType<Button>().ToList();
        var actionPicker = controls.OfType<ComboBox>().Single(p =>
            AutomationProperties.GetName(p) == "Действие при коротком нажатии");

        void ClickHotspot(string name) => Click(buttons.Single(b => AutomationProperties.GetName(b) == name));

        var slidesMode = controls.OfType<RadioButton>().Single(b => AutomationProperties.GetName(b) == "Для слайдов");
        var customMode = controls.OfType<RadioButton>().Single(b => AutomationProperties.GetName(b) == "Свои назначения");
        Expect(slidesMode.IsEffectivelyVisible && customMode.IsEffectivelyVisible && slidesMode.IsChecked == true,
               "Both modes appear at startup with slide mode selected");
        window.SetSlideMode(false);
        Expect(customMode.IsChecked == true && slidesMode.IsChecked == false && modes.Count == 0,
               "The window reflects a saved mode without requesting a change");
        slidesMode.IsChecked = true;
        customMode.IsChecked = true;
        Expect(modes.SequenceEqual(new[] { true, false }) && bindings.Count == 0,
               "Each user mode switch requests only the chosen mode");

        window.SetBindings(new Dictionary<string, string> { ["round"] = "end" });
        window.UpdateStatus("Ожидаю JX-11", true, true);
        ClickHotspot("Нижняя круглая");
        Expect((string?)actionPicker.SelectedItem == "Последний слайд", "Saved action appears after selecting round button");
        actionPicker.SelectedItem = "Предыдущий слайд";
        Expect(bindings.SequenceEqual(new[] { ("round", "previous") }), "Selecting a new assignment sends exactly one change");
        ClickHotspot("Колёсико");
        var wheelDown = controls.OfType<ComboBox>().Single(p =>
            AutomationProperties.GetName(p) == "Прокрутка к себе");
        Expect(actionPicker.IsEffectivelyVisible && wheelDown.IsEffectivelyVisible &&
               AutomationProperties.GetName(actionPicker) == "Прокрутка от себя", "Both wheel directions are editable");
        Expect((string?)actionPicker.SelectedItem == "Предыдущий слайд" && (string?)wheelDown.SelectedItem == "Следующий слайд",
               "Default wheel directions scroll to previous and next slides");
        actionPicker.SelectedItem = "Первый слайд";
        wheelDown.SelectedItem = "Без действия";
        ClickHotspot("Нижняя круглая");
        Expect(!wheelDown.IsEffectivelyVisible && (string?)actionPicker.SelectedItem == "Предыдущий слайд",
               "Button assignment stays independent of wheel edits");
        ClickHotspot("Колёсико");
        Expect((string?)actionPicker.SelectedItem == "Первый слайд" && (string?)wheelDown.SelectedItem == "Без действия",
               "Wheel direction choices survive switching controls");
        Expect(bindings.SequenceEqual(new[] { ("round", "previous"), ("wheelUp", "start"), ("wheelDown", "none") }),
               "Each wheel edit emits one change for its own direction");

        var permissionButton = buttons.Single(b => b.Content as string == "Разрешения…");
        Expect(permissionButton.IsVisible, "Permission button shown on request");
        Click(permissionButton);
        window.UpdateStatus("Подключено", true, false);
        Expect(!permissionButton.IsVisible, "Permission button hidden when ready");
        Click(buttons.Single(b => b.Content as string == "Подключить"));
        Expect(permissions == 1 && connects == 1, "Each button invokes its own callback once");

        controls.OfType<ToggleSwitch>().Single().IsChecked = false;
        Expect(toggles.SequenceEqual(new[] { false }), "Status updates never echo as user toggle requests");
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Expect(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
    }
}
