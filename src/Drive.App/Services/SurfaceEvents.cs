using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;
using System.Windows.Threading;

namespace Drive.App.Services;

// Hidden native receiver only. Never instantiate the WPF dashboard to receive power events.
internal sealed class SurfaceEvents : Forms.NativeWindow, IDisposable
{
    private const int PowerBroadcast = 0x218;
    private static readonly Guid Display = new("2b84c20e-ad23-4ddf-93db-05ffbd7efca5");
    private readonly Dispatcher dispatcher;
    private readonly nint displayCookie;
    private readonly DispatcherTimer settle;
    private bool displayOn = true, suspended, disposed;
    public bool Available => !suspended && displayOn;
    public bool Battery => System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus
        != System.Windows.Forms.PowerLineStatus.Online;
    public event Action? Changed;
    public event Action? Settled;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint RegisterPowerSettingNotification(nint owner, in Guid setting, int flags);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterPowerSettingNotification(nint cookie);

    public SurfaceEvents(Dispatcher dispatcher)
    {
        this.dispatcher=dispatcher;
        settle = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
            { Interval=TimeSpan.FromSeconds(4) };
        settle.Tick += (_,_) => { settle.Stop(); if (Available && !disposed) Settled?.Invoke(); };
        // Invisible top-level window for broadcast power events, no taskbar button.
        CreateHandle(new Forms.CreateParams
        {
            Caption="DamgowaDrive.Power", Style=unchecked((int)0x80000000), ExStyle=0x08000080,
            Width=0,Height=0
        });
        displayCookie = RegisterPowerSettingNotification(Handle, in Display, 0);
        if (displayCookie == 0) Vault.Log("DisplayHookUnavailable");
        NetworkChange.NetworkAddressChanged += Address;
        NetworkChange.NetworkAvailabilityChanged += Availability;
    }
    private void Address(object? sender, EventArgs e) => dispatcher.InvokeAsync(Refresh);
    private void Availability(object? sender, NetworkAvailabilityEventArgs e) => dispatcher.InvokeAsync(Refresh);
    private void Refresh()
    {
        if (disposed) return;
        settle.Stop();
        Changed?.Invoke();
        if (Available) settle.Start();
    }

    protected override void WndProc(ref Forms.Message message)
    {
        if (!disposed && message.Msg==PowerBroadcast) PowerChanged(message.WParam,message.LParam);
        base.WndProc(ref message);
    }

    private void PowerChanged(nint w,nint data)
    {
        switch ((int)w)
        {
            case 0x04: suspended = true; break; // PBT_APMSUSPEND
            case 0x07: case 0x12: suspended = false; break; // resume / automatic resume
            case 0x0a: break; // power source changed
            case 0x8013 when data != 0 && Marshal.PtrToStructure<Guid>(data) == Display
                && Marshal.ReadInt32(data,16) >= 4:
                displayOn = Marshal.ReadInt32(data,20) != 0;
                break;
            default: return;
        }
        Refresh();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        settle.Stop();
        NetworkChange.NetworkAddressChanged -= Address;
        NetworkChange.NetworkAvailabilityChanged -= Availability;
        if (displayCookie != 0) UnregisterPowerSettingNotification(displayCookie);
        DestroyHandle();
    }
}
