namespace Kolechko;

// Lifecycle and binding operations are called on the UI thread. Platform adapters own
// the device handle and release it before Stop/Dispose returns.
internal interface IRingBackend : IDisposable
{
    bool Running { get; }
    bool Supported { get; }
    string? PermissionHint { get; }
    int ConnectedCount();
    bool Start(out string message);
    void Stop();
    void SetBinding(string button, string action);
    void OpenBluetooth();
    void RequestPermissions();
}
