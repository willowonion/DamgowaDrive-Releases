using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Drive.App.Services;

/// <summary>Browse disk shares of one explicitly paired NAS. Do not create a drive to obtain the list.</summary>
internal static class ShareBrowser
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Info { public IntPtr Name; public uint Type; public IntPtr Remark; }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LogonUserW(string username, string? domain, string password,
        uint type, uint provider, out SafeAccessTokenHandle token);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint NetShareEnum(string server, uint level, out IntPtr buffer, uint maxBytes,
        out uint count, out uint total, ref uint resume);

    [DllImport("netapi32.dll", ExactSpelling = true)]
    private static extern uint NetApiBufferFree(IntPtr buffer);

    public static Task<string[]> BrowseAsync(LanBinding binding, string user, string password) => Task.Run(() =>
    {
        SmbNas.ValidateLogin(user, password);
        binding.Validate();
        LocalNas.VerifyImmediately(binding);
        string account = user;
        string? domain = user.Contains('@') ? null : binding.Ip;
        int slash = user.IndexOf('\\');
        if (slash >= 0)
        {
            domain = user[..slash];
            account = user[(slash + 1)..];
            if (account.Length == 0 || domain.Length == 0 || account.Contains('\\')) throw new DriveException("BadLogin");
        }
        // NEW_CREDENTIALS + WINNT50 scope the outbound credentials to a temporary logon session.
        if (!LogonUserW(account, domain, password, 9, 3, out var token))
            throw new DriveException("BrowseFailed");
        using (token)
            return WindowsIdentity.RunImpersonated(token, () => Read(binding));
    });

    private static string[] Read(LanBinding binding)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        uint resume = 0;
        int stride = Marshal.SizeOf<Info>();
        for (var page = 0; page < 16; page++)
        {
            var code = NetShareEnum(@"\\" + binding.Ip, 1, out var buffer, 65536, out uint count, out _, ref resume);
            try
            {
                if (code is 5 or 86 or 1326 or 1909) throw new DriveException("BrowseDenied");
                if (code is not (0 or 234) || count > 65536 / stride || (count > 0 && buffer == IntPtr.Zero))
                    throw new DriveException("BrowseFailed");
                for (int i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<Info>(buffer + i * stride);
                    var name = Marshal.PtrToStringUni(item.Name);
                    if (SmbNas.VisibleFolder(name, item.Type)) names.Add(name!);
                }
                if (code == 0) return names.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToArray();
                if (count == 0) break;
            }
            finally { if (buffer != IntPtr.Zero) NetApiBufferFree(buffer); }
        }
        throw new DriveException("BrowseFailed");
    }
}
