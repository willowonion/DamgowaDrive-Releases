using System.Runtime.InteropServices;

namespace Drive.Core;

public static class WebDavSupport
{
    public const string Page = "https://winfsp.dev/rel/";

    public static string? Problem(bool hasEngine, string? engineIssue, string fspVersion) =>
        !hasEngine ? engineIssue ?? "MissingRclone" :
        string.IsNullOrWhiteSpace(fspVersion) ? "MissingWinFsp" : null;

    public static bool Offer(ConnectionMode mode, string? issue) =>
        mode is ConnectionMode.WebDav or ConnectionMode.Automatic && issue == "MissingWinFsp";

    // A partial install or a driver for a different CPU cannot satisfy this mount.
    public static string? FindPair(IEnumerable<string> roots, Architecture platform)
    {
        string? suffix=platform switch { Architecture.Arm64=>"a64", Architecture.X64=>"x64", _=>null };
        if (suffix==null) return null;
        foreach (string root in roots)
        {
            if (!Path.IsPathFullyQualified(root)) continue;
            var stem=Path.Combine(root,"bin","winfsp-"+suffix);
            if (NativeFiles.Matches(stem+".dll",platform) && NativeFiles.Matches(stem+".sys",platform))
                return stem+".dll";
        }
        return null;
    }
}
