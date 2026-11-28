using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using HidSharp;

namespace Kolechko;

// Only HID collections belonging to the paired Bluetooth ring are opened.
internal sealed class WindowsRingBackend : IRingBackend
{
    private readonly object gate = new();
    private readonly Dictionary<string, string> bindings = new()
    {
        ["left"] = "previous", ["right"] = "next", ["center"] = "none", ["round"] = "none",
        ["wheelUp"] = "previous", ["wheelDown"] = "next"
    };
    private sealed record Endpoint(string Device, HidDevice Collection);
    private sealed record Reader(HidStream Stream, int BufferSize);
    private readonly List<Reader> readers = [];
    private int generation;
    private string? failure;
    private bool active;
    public bool Supported => OperatingSystem.IsWindows();
    public bool Running { get { lock (gate) return active; } }
    public string? PermissionHint => Supported ? null : "Для этой версии требуется Windows.";

    private static List<Endpoint> Endpoints()
    {
        var result = new List<Endpoint>();
        foreach (var device in DeviceList.Local.GetHidDevices())
        {
            try
            {
                var identity = WindowsBluetooth(device.DevicePath);
                if (identity is null) continue;
                if (!identity.Value.NamedRing && device.GetProductName() != "JX-11") continue;
                result.Add(new(identity.Value.Id, device));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return result;
    }

    public int ConnectedCount()
    {
        try { return Endpoints().Select(e => e.Device).Distinct(StringComparer.OrdinalIgnoreCase).Count(); }
        catch (Exception ex) { lock (gate) failure = ex.Message; return -1; }
    }

    public bool Start(out string message)
    {
        if (Running) { message = "Управление включено."; return true; }

        Stop();
        lock (gate)
        {
            if (failure is not null)
            {
                message = failure;
                failure = null;
                return false;
            }
        }
        if (!Supported) { message = PermissionHint!; return false; }
        try
        {
            var endpoints = Endpoints();
            var count = endpoints.Select(e => e.Device).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if (count != 1)
            {
                message = count == 0 ? "Подключите JX-11 по Bluetooth." : "Оставьте подключённым одно кольцо JX-11.";
                return false;
            }
            var skipped = 0;
            foreach (var endpoint in endpoints)
            {
                try
                {
                    int size = endpoint.Collection.GetMaxInputReportLength();
                    if (size < 1) continue; // Output-only collection.
                    var stream = endpoint.Collection.Open();
                    stream.ReadTimeout = 300;
                    readers.Add(new(stream, size));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; }
            }
            if (readers.Count == 0)
                throw new IOException("Windows закрыла доступ к HID-интерфейсам JX-11.");
            int session;
            lock (gate)
            {
                active = true;
                failure = null;
                session = generation;
            }
            foreach (var reader in readers) Task.Run(() => ReadReports(reader, session));
            message = "Управление включено. Исходные сигналы кольца также могут поступать в приложение.";
            if (skipped > 0) message += $" Недоступных HID-интерфейсов: {skipped}.";
            return true;
        }
        catch (Exception ex)
        {
            Stop();
            message = $"Не удалось включить управление. {ex.Message}";
            return false;
        }
    }

    private void ReadReports(Reader reader, int session)
    {
        var buffer = new byte[reader.BufferSize];
        var decoder = new RingReports();
        try
        {
            while (true)
            {
                lock (gate) if (!active || generation != session) return;
                int length;
                try { length = reader.Stream.Read(buffer); }
                catch (TimeoutException) { continue; }
                if (length == 0) throw new IOException("Кольцо отключено.");
                string? button = decoder.Decode(buffer.AsSpan(0, length), Environment.TickCount64);
                if (button is null) continue;
                lock (gate)
                {
                    if (!active || generation != session) return;
                    if (bindings[button] != "none") SendKey(bindings[button]);
                }
            }
        }
        catch (Exception ex)
        {
            lock (gate)
            {
                if (!active || generation != session) return;
                active = false;
                failure = $"Чтение JX-11 остановлено. {ex.Message}";
            }
        }
    }

    public void Stop()
    {
        lock (gate)
        {
            active = false;
            generation++;
        }
        foreach (var reader in readers) reader.Stream.Dispose();
        readers.Clear();
    }

    public void SetBinding(string button, string action)
    {
        lock (gate)
        {
            if (!bindings.ContainsKey(button) || action is not ("previous" or "next" or "start" or "end" or "none"))
                throw new ArgumentOutOfRangeException(nameof(action));
            bindings[button] = action;
        }
    }

    public void Dispose() => Stop();
    public void RequestPermissions() => OpenBluetooth();
    public void OpenBluetooth() =>
        Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true })?.Dispose();

    private static void SendKey(string action)
    {
        ushort key = action switch { "previous" => 0x25, "next" => 0x27, "start" => 0x24, "end" => 0x23, _ => throw new InvalidOperationException() };
        var press = new Input { Type = 1, Data = new InputData { Key = new KeyboardInput { VirtualKey = key, Flags = 1 } } };
        var release = press;
        release.Data.Key.Flags |= 2;
        if (SendInput(2, new[] { press, release }, Marshal.SizeOf<Input>()) != 2)
            throw new IOException("Windows не разрешила отправить клавишу в активное окно.");
    }

    // Windows HID collections belonging to a single physical device have different
    // paths. Walk PnP ancestry to the Bluetooth device instance for stable grouping.
    private static (string Id, bool NamedRing)? WindowsBluetooth(string path)
    {
        var property = new PropertyKey { Format = new("78C34FC8-104A-4ACA-9EA4-524D52996E57"), Id = 256 };
        var bytes = new byte[4096];
        uint len = (uint)bytes.Length;
        if (CM_Get_Device_Interface_PropertyW(path, ref property, out _, bytes, ref len, 0) != 0) return null;
        var instance = Encoding.Unicode.GetString(bytes, 0, (int)len).TrimEnd('\0');
        if (CM_Locate_DevNodeW(out uint node, instance, 0) != 0) return null;
        bool named = false;
        string? bluetoothService = null;
        var friendly = new PropertyKey { Format = new("B725F130-47EF-101A-A5F1-02608C9EEBAC"), Id = 10 };
        for (int i = 0; i < 20; ++i)
        {
            len = (uint)bytes.Length;
            if (CM_Get_DevNode_PropertyW(node, ref friendly, out _, bytes, ref len, 0) == 0)
                named |= Encoding.Unicode.GetString(bytes, 0, (int)len).TrimEnd('\0') == "JX-11";
            var id = new StringBuilder(512);
            if (CM_Get_Device_IDW(node, id, (uint)id.Capacity, 0) != 0) break;
            var s = id.ToString();
            if (s.StartsWith(@"BTHLE\DEV_", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith(@"BTHENUM\DEV_", StringComparison.OrdinalIgnoreCase)) return (s, named);
            // Some classic HID service PDOs attach to the radio directly,
            // without a physical BTHENUM\DEV_ ancestor.
            if (s.StartsWith(@"BTHENUM\{", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith(@"BTHLEDEVICE\{", StringComparison.OrdinalIgnoreCase))
                bluetoothService ??= s;
            if (CM_Get_Parent(out uint parent, node, 0) != 0) break;
            node = parent;
        }
        return bluetoothService is null ? null : (bluetoothService, named);
    }

    [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid Format; public uint Id; }
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern uint CM_Get_Device_Interface_PropertyW(string path, ref PropertyKey key, out uint type, [Out] byte[] buf, ref uint size, uint flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern uint CM_Get_DevNode_PropertyW(uint node, ref PropertyKey key, out uint type, [Out] byte[] buf, ref uint size, uint flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern uint CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern uint CM_Get_Device_IDW(uint node, StringBuilder buf, uint size, uint flags);
    [DllImport("cfgmgr32")] private static extern uint CM_Get_Parent(out uint parent, uint node, uint flags);

    [StructLayout(LayoutKind.Sequential)] private struct KeyboardInput { public ushort VirtualKey, Scan; public uint Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput { public int X, Y; public uint Data, Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Explicit)] private struct InputData { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyboardInput Key; }
    [StructLayout(LayoutKind.Sequential)] private struct Input { public uint Type; public InputData Data; }
    [DllImport("user32", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
}
