using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace Drive.App.Services;

internal static class ExplorerIcons
{
    private const string UserRoot = @"Software\Classes\Applications\Explorer.exe\Drives\";
    private const string MachineRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\DriveIcons\";
    private const string Marker = "WillowOnion.DamgowaDrive.Icon.v1";
    private static readonly string Icon = Path.Combine(AppContext.BaseDirectory, "Assets", "DamgowaDrive.ico");

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern void SHChangeNotify(int change, uint flags, string? path, IntPtr other);

    // A crashed instance can leave a stale registration. Only the holder of running.lock can sweep it.
    public static void ClearOwned()
    {
        for (char c = 'D'; c <= 'Z'; c++) Set(c, false);
    }

    public static void Set(char letter, bool attach)
    {
        if (letter is < 'D' or > 'Z') return;
        try
        {
            if (attach && !File.Exists(Icon)) { Vault.Log("DriveIconMissing"); return; }
            string part = letter + @"\DefaultIcon";
            string path = UserRoot + part;
            using var machine = attach ? Registry.LocalMachine.OpenSubKey(MachineRoot + part) : null;
            using var existing = Registry.CurrentUser.OpenSubKey(path);
            object? Read(RegistryKey? key, string name) =>
                key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            var current = Read(existing, "");
            var marker = Read(existing, Marker);
            var action = DriveIconPolicy.Decide(letter, attach, current, marker, Read(machine, "") != null);
            if (action == IconChange.None) return;
            if (action == IconChange.PreserveCustom) { Vault.Log("CustomDriveIconPreserved"); return; }

            if (action == IconChange.Install)
            {
                using var slot = Registry.CurrentUser.CreateSubKey(path, true, RegistryOptions.Volatile);
                if (Read(slot, "") != null || Read(slot, Marker) != null) return;
                slot.SetValue(Marker, Icon, RegistryValueKind.String);
                if (Read(slot, "") != null) { slot.DeleteValue(Marker, false); return; }
                slot.SetValue("", Icon, RegistryValueKind.String);
            }
            else
            {
                using var slot = Registry.CurrentUser.OpenSubKey(path, true);
                if (slot == null || !Equals(marker, Read(slot, Marker))) return;
                if (action == IconChange.Remove && Equals(marker, Read(slot, "")))
                    slot.DeleteValue("", false);
                slot.DeleteValue(Marker, false);
                if (action == IconChange.ForgetMarker) return;
            }
            // Invalidate the icon cache and the specific item without restarting Explorer.
            SHChangeNotify(0x08000000, 0, null, IntPtr.Zero);
            SHChangeNotify(0x00002000, 0x0005, letter + @":\", IntPtr.Zero);
        }
        catch (Exception)
        {
            // Cosmetic integration must never block connection, transfer or safe disconnection.
            Vault.Log("DriveIconUnavailable");
        }
    }
}
