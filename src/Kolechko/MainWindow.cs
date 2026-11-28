using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;

namespace Kolechko;

public sealed class MainWindow : Window
{
    private sealed record Part(string Id, string Name, double X, double Y, double W, double H);
    private sealed record ActionChoice(string Id, string Name);

    // Coordinates are normalized to the portrait illustration, with the wheel at the top.
    private static readonly Part[] Parts =
    {
        new("left", "Левая стрелка", .26, .48, .16, .11),
        new("right", "Правая стрелка", .74, .48, .16, .11),
        new("center", "Центральная овальная", .50, .605, .16, .18),
        new("round", "Нижняя круглая", .50, .783, .12, .08),
        new("wheel", "Колёсико", .50, .26, .18, .24)
    };
    private static readonly ActionChoice[] Actions =
    {
        new("previous", "Предыдущий слайд"), new("next", "Следующий слайд"),
        new("start", "Первый слайд"), new("end", "Последний слайд"), new("none", "Без действия")
    };

    private static readonly IBrush Ink = Brush.Parse("#162524");
    private static readonly IBrush Secondary = Brush.Parse("#4F605C");
    private static readonly IBrush Outline = Brush.Parse("#C8D4CE");
    private readonly Dictionary<string, string> bindings = RingSettings.DefaultBindings();
    private readonly Dictionary<string, Button> hotspots = new();
    private readonly Border updateNotice = new() { IsVisible = false };
    private readonly ToggleSwitch power = new() { OnContent = "Включено", OffContent = "Выключено" };
    private readonly TextBlock statusText = Label("Проверяем соединение…", 14);
    private readonly Button permissions = new() { Content = "Разрешения…", IsVisible = false };
    private readonly RadioButton slidesMode = new() { Content = "Для слайдов", GroupName = "mode" };
    private readonly RadioButton customMode = new() { Content = "Свои назначения", GroupName = "mode" };
    private readonly TextBlock modeHint = Label("", 13);
    private readonly ComboBox partPicker = new();
    private readonly ComboBox actionPicker = new();
    private readonly TextBlock actionLabel = Label("Короткое нажатие", 14, FontWeight.SemiBold);
    private readonly ComboBox wheelDownPicker = new();
    private readonly StackPanel wheelDownGroup = new() { Spacing = 5 };
    private readonly TextBlock explanation = Label("", 13);
    private readonly Bitmap artwork;
    private int selected;
    private bool updating;
    private bool settingMode;

    public event Action<string, string>? BindingChanged;
    public event Action<bool>? SlideModeChanged;
    public event Action<bool>? Toggled;
    public event Action? ConnectRequested;
    public event Action? PermissionsRequested;

    public MainWindow()
    {
        Title = "Колечко";
        using (var icon = AssetLoader.Open(new Uri("avares://Kolechko/Assets/logo.png")))
            Icon = new WindowIcon(icon);
        Width = 680;
        Height = 664;
        MinWidth = 580;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        RequestedThemeVariant = ThemeVariant.Light;
        Background = Brushes.White;
        using (var stream = AssetLoader.Open(new Uri("avares://Kolechko/Assets/kolechko-ring.png")))
            artwork = new Bitmap(stream);
        Closed += (_, _) => artwork.Dispose();

        var body = new StackPanel { Spacing = 18, Margin = new Thickness(28, 24) };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var title = Label("Колечко", 30, FontWeight.Bold);
        header.Children.Add(title);
        Grid.SetColumn(power, 1);
        power.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(power, "Управление кольцом");
        power.IsCheckedChanged += (_, _) => { if (!updating) Toggled?.Invoke(power.IsChecked == true); };
        header.Children.Add(power);
        body.Children.Add(header);
        body.Children.Add(updateNotice);

        var statusRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
        var connection = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        connection.Children.Add(Label("Bluetooth · JX-11", 14, FontWeight.SemiBold));
        statusText.Foreground = Secondary;
        connection.Children.Add(statusText);
        statusRow.Children.Add(connection);
        permissions.Margin = new Thickness(8, 0, 0, 0);
        permissions.Click += (_, _) => PermissionsRequested?.Invoke();
        Grid.SetColumn(permissions, 1);
        statusRow.Children.Add(permissions);
        var connect = new Button { Content = "Подключить", Margin = new Thickness(8, 0, 0, 0) };
        connect.Click += (_, _) => ConnectRequested?.Invoke();
        Grid.SetColumn(connect, 2);
        statusRow.Children.Add(connect);
        body.Children.Add(statusRow);
        body.Children.Add(new Border { Background = Outline, Height = 1 });

        var modeGroup = new StackPanel { Spacing = 3 };
        var modeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 18 };
        var modeLabel = Label("Режим", 16, FontWeight.SemiBold);
        modeLabel.VerticalAlignment = VerticalAlignment.Center;
        modeRow.Children.Add(modeLabel);
        modeRow.Children.Add(slidesMode);
        modeRow.Children.Add(customMode);
        AutomationProperties.SetName(slidesMode, "Для слайдов");
        AutomationProperties.SetName(customMode, "Свои назначения");
        slidesMode.IsCheckedChanged += (_, _) => OnModeChecked(slidesMode, true);
        customMode.IsCheckedChanged += (_, _) => OnModeChecked(customMode, false);
        modeHint.Foreground = Secondary;
        modeGroup.Children.Add(modeRow);
        modeGroup.Children.Add(modeHint);
        body.Children.Add(modeGroup);
        SetSlideMode(true);

        var caption = new StackPanel { Spacing = 3 };
        caption.Children.Add(Label("Назначения", 21, FontWeight.SemiBold));
        caption.Children.Add(Label("Выберите на рисунке кнопку или колёсико.", 14));
        body.Children.Add(caption);

        var editor = new Grid { ColumnDefinitions = new ColumnDefinitions("210,20,*") };
        editor.Children.Add(CreateIllustration());
        var inspector = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 13 };
        Grid.SetColumn(inspector, 2);
        editor.Children.Add(inspector);

        partPicker.ItemsSource = Array.ConvertAll(Parts, item => item.Name);
        partPicker.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(partPicker, "Элемент кольца");
        var partGroup = new StackPanel { Spacing = 5 };
        partGroup.Children.Add(Label("Элемент кольца", 14, FontWeight.SemiBold));
        partGroup.Children.Add(partPicker);
        inspector.Children.Add(partGroup);
        partPicker.SelectionChanged += (_, _) =>
        {
            if (!updating && partPicker.SelectedIndex >= 0) SelectPart(partPicker.SelectedIndex);
        };

        var actionGroup = new StackPanel { Spacing = 5 };
        ConfigureActionPicker(actionPicker, () => Parts[selected].Id == "wheel" ? "wheelUp" : Parts[selected].Id);
        actionGroup.Children.Add(actionLabel);
        actionGroup.Children.Add(actionPicker);
        inspector.Children.Add(actionGroup);
        ConfigureActionPicker(wheelDownPicker, () => "wheelDown");
        AutomationProperties.SetName(wheelDownPicker, "Прокрутка к себе");
        wheelDownGroup.Children.Add(Label("Прокрутка к себе", 14, FontWeight.SemiBold));
        wheelDownGroup.Children.Add(wheelDownPicker);
        inspector.Children.Add(wheelDownGroup);
        explanation.Foreground = Secondary;
        inspector.Children.Add(explanation);
        body.Children.Add(editor);
        Content = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        SelectPart(0);
    }

    internal void ShowUpdate(KolechkoUpdate update)
    {
        var content = new StackPanel { Spacing = 6 };
        content.Children.Add(Label($"Доступна версия {update.Version}", 16, FontWeight.SemiBold));
        var hint = Label(update.CanDownload
            ? "Можно скачать обновление и проверить файл перед установкой."
            : "Скачайте установщик с GitHub через браузер.", 14);
        content.Children.Add(hint);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var download = new Button { Content = "Обновить", IsVisible = update.CanDownload };
        var install = new Button { Content = "Открыть установщик", IsVisible = false };
        var browser = new Button { Content = "Скачать в браузере", IsVisible = !update.CanDownload };
        var later = new Button { Content = "Позже" };
        CancellationTokenSource? transfer = null;
        string? verifiedFile = null;
        Closed += (_, _) => transfer?.Cancel();
        download.Click += async (_, _) =>
        {
            if (transfer != null) return;
            using var request = new CancellationTokenSource();
            transfer = request;
            download.IsEnabled = false;
            later.Content = "Отменить";
            browser.IsVisible = false;
            hint.Text = "Подключение к GitHub…";
            var progress = new Progress<int>(percent =>
            {
                if (transfer == request) hint.Text = $"Скачивание обновления · {percent}%";
            });
            try
            {
                verifiedFile = await InstallerDownload.FetchAsync(update, progress, request.Token);
                if (request.IsCancellationRequested) return;
                hint.Text = "Установщик скачан. Контрольная сумма совпала.";
                download.IsVisible = false;
                install.IsVisible = true;
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested)
            {
                hint.Text = "Скачивание отменено.";
            }
            catch (Exception error) when (error is HttpRequestException or IOException or
                UnauthorizedAccessException or OperationCanceledException or System.Security.Cryptography.CryptographicException or InvalidDataException)
            {
                hint.Text = "Не удалось скачать или проверить установщик. Повторите попытку или откройте GitHub.";
                browser.IsVisible = true;
            }
            finally
            {
                transfer = null;
                download.IsEnabled = true;
                later.Content = "Позже";
            }
        };
        install.Click += async (_, _) =>
        {
            if (verifiedFile == null || transfer != null) return;
            using var request = new CancellationTokenSource();
            transfer = request;
            install.IsEnabled = false;
            later.Content = "Отменить";
            try
            {
                await InstallerDownload.OpenAsync(verifiedFile, update, request.Token);
                updateNotice.IsVisible = false;
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception error) when (error is InvalidDataException or FileNotFoundException or DirectoryNotFoundException)
            {
                verifiedFile = null;
                install.IsVisible = false;
                download.IsVisible = true;
                browser.IsVisible = true;
                hint.Text = "Скачанный файл изменился или был удалён. Загрузите его ещё раз.";
            }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException or
                                          UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or NotSupportedException or InvalidOperationException)
            {
                hint.Text = "Не удалось открыть установщик. Можно скачать его в браузере.";
                browser.IsVisible = true;
            }
            finally
            {
                transfer = null;
                install.IsEnabled = true;
                later.Content = "Позже";
            }
        };
        browser.Click += async (_, _) =>
        {
            try
            {
                if (await Launcher.LaunchUriAsync(update.Installer))
                {
                    updateNotice.IsVisible = false;
                    return;
                }
            }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException or
                                          NotSupportedException or InvalidOperationException)
            { }
            hint.Text = "Не удалось открыть браузер. Проверьте браузер по умолчанию и попробуйте ещё раз.";
        };
        later.Click += (_, _) =>
        {
            if (transfer != null) transfer.Cancel();
            else updateNotice.IsVisible = false;
        };
        buttons.Children.Add(download);
        buttons.Children.Add(install);
        buttons.Children.Add(browser);
        buttons.Children.Add(later);
        content.Children.Add(buttons);
        updateNotice.Child = content;
        updateNotice.Background = Brush.Parse("#EAF5F0");
        updateNotice.Padding = new Thickness(14, 10);
        updateNotice.CornerRadius = new CornerRadius(8);
        updateNotice.IsVisible = true;
    }

    private void ConfigureActionPicker(ComboBox picker, Func<string> bindingId)
    {
        picker.HorizontalAlignment = HorizontalAlignment.Stretch;
        picker.ItemsSource = Array.ConvertAll(Actions, item => item.Name);
        picker.SelectionChanged += (_, _) =>
        {
            if (updating || picker.SelectedIndex < 0) return;
            string id = bindingId();
            string action = Actions[picker.SelectedIndex].Id;
            bindings[id] = action;
            BindingChanged?.Invoke(id, action);
        };
    }

    private static TextBlock Label(string text, double size, FontWeight? weight = null) => new()
    {
        Text = text, FontSize = size, FontWeight = weight ?? FontWeight.Normal,
        Foreground = Ink, TextWrapping = TextWrapping.Wrap
    };

    private Control CreateIllustration()
    {
        const double width = 192, height = 288;
        var canvas = new Canvas { Width = width, Height = height };
        canvas.Children.Add(new Image { Source = artwork, Width = width, Height = height, Stretch = Stretch.Uniform });
        for (int index = 0; index < Parts.Length; index++)
        {
            int capture = index;
            var part = Parts[index];
            var button = new Button
            {
                Width = Math.Max(26, width * part.W), Height = Math.Max(26, height * part.H),
                Padding = new Thickness(0), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8),
                Template = new FuncControlTemplate<Button>((owner, _) =>
                {
                    var outline = new Border { CornerRadius = owner.CornerRadius, BorderThickness = owner.BorderThickness };
                    outline.Bind(Border.BackgroundProperty, owner.GetObservable(Button.BackgroundProperty));
                    outline.Bind(Border.BorderBrushProperty, owner.GetObservable(Button.BorderBrushProperty));
                    return outline;
                })
            };
            AutomationProperties.SetName(button, part.Name);
            ToolTip.SetTip(button, part.Name);
            Canvas.SetLeft(button, width * part.X - button.Width / 2);
            Canvas.SetTop(button, height * part.Y - button.Height / 2);
            button.Click += (_, _) => SelectPart(capture);
            button.PointerEntered += (_, _) => PaintHotspot(part.Id, button);
            button.PointerExited += (_, _) => PaintHotspot(part.Id, button);
            button.GotFocus += (_, _) => PaintHotspot(part.Id, button);
            button.LostFocus += (_, _) => PaintHotspot(part.Id, button);
            hotspots.Add(part.Id, button);
            canvas.Children.Add(button);
        }
        return new Border
        {
            Padding = new Thickness(9), Background = Brush.Parse("#F1F5F2"),
            CornerRadius = new CornerRadius(12), Child = canvas, VerticalAlignment = VerticalAlignment.Center
        };
    }

    private void PaintHotspot(string id, Button button)
    {
        bool active = Parts[selected].Id == id;
        button.BorderBrush = active ? Brush.Parse("#85E9D4") :
            button.IsPointerOver || button.IsFocused ? Brushes.White : Brushes.Transparent;
        button.Background = active ? Brush.Parse("#5535B299") : Brushes.Transparent;
    }

    private void SelectPart(int index)
    {
        selected = index;
        string id = Parts[index].Id;
        updating = true;
        partPicker.SelectedIndex = index;
        bool wheel = id == "wheel";
        wheelDownGroup.IsVisible = wheel;
        actionLabel.Text = wheel ? "Прокрутка от себя" : "Короткое нажатие";
        AutomationProperties.SetName(actionPicker, wheel ? "Прокрутка от себя" : "Действие при коротком нажатии");
        actionPicker.SelectedIndex = Array.FindIndex(Actions, a => a.Id == bindings[wheel ? "wheelUp" : id]);
        if (wheel)
            wheelDownPicker.SelectedIndex = Array.FindIndex(Actions, a => a.Id == bindings["wheelDown"]);
        explanation.Text = id switch
        {
            "wheel" => "Откройте презентацию и прокрутите колёсико в нужном направлении.",
            "round" => "Удержание выключает или включает кольцо. Если при удержании кольцо также передаст короткое нажатие, выполнится и выбранное действие.",
            _ => "Действие применяется сразу. Откройте презентацию, чтобы управлять слайдами."
        };
        foreach (var item in hotspots) PaintHotspot(item.Key, item.Value);
        updating = false;
    }

    public void SetBindings(IReadOnlyDictionary<string, string> values)
    {
        foreach (var (id, action) in values)
            if (bindings.ContainsKey(id) && Array.Exists(Actions, item => item.Id == action))
                bindings[id] = action;
        SelectPart(selected);
    }

    private void OnModeChecked(RadioButton mode, bool slides)
    {
        if (mode.IsChecked != true) return;
        modeHint.Text = slides
            ? "Стрелки и колёсико листают слайды. Правка включит «Свои назначения»."
            : "При смене режима ваши назначения сохранятся.";
        if (!settingMode) SlideModeChanged?.Invoke(slides);
    }

    public void SetSlideMode(bool slides)
    {
        settingMode = true;
        slidesMode.IsChecked = slides;
        customMode.IsChecked = !slides;
        settingMode = false;
    }

    public void UpdateStatus(string status, bool enabled, bool showPermissions)
    {
        if (statusText.Text != status) statusText.Text = status;
        permissions.IsVisible = showPermissions;
        updating = true;
        power.IsChecked = enabled;
        updating = false;
    }
}
