namespace Drive.Core;

public enum IconChange { None, Install, Remove, ForgetMarker, PreserveCustom }

/// <summary>Only claim a free icon slot. A changed value belongs to the user even if our marker remains.</summary>
public static class DriveIconPolicy
{
    public static IconChange Decide(char letter, bool attach, object? value, object? marker, bool machineOverride)
    {
        if (letter is < 'D' or > 'Z') return IconChange.None;
        if (marker is string path && path.Length > 0)
        {
            if (value is not string current || path != current) return IconChange.ForgetMarker;
            return attach && !machineOverride ? IconChange.None : IconChange.Remove;
        }
        if (!attach) return IconChange.None;
        if (value != null || marker != null || machineOverride) return IconChange.PreserveCustom;
        return IconChange.Install;
    }
}
