using System.Text.Json.Serialization;

namespace Drive.Core;

public sealed class DriveException(string code) : Exception(code)
{
    public string Code { get; } = code;
    public static string Classify(Exception error) => error switch
    {
        DriveException known => known.Code,
        TimeoutException or OperationCanceledException => "Timeout",
        HttpRequestException => "ControlError",
        UnauthorizedAccessException or IOException => "StorageError",
        System.Security.Cryptography.CryptographicException => "Locked",
        _ => "Unexpected"
    };
}

public sealed record Profile(Guid Id, string Name, string Host, int Port, bool Https,
    string Folder, string User, string Password, char Letter, bool AutoConnect,
    bool ReadOnly, bool FullCache, int MaxGiB, int AgeHours, bool AutoReconnect = true,
    ConnectionMode Mode = ConnectionMode.WebDav, LanBinding? Lan = null)
{
    [JsonIgnore] public GroupRole Role { get; init; }
    [JsonIgnore] public bool Managed => Role != GroupRole.None;
    [JsonIgnore] public Guid? NasId { get; init; }
    [JsonIgnore] public string? NasName { get; init; }
    [JsonIgnore] public string Point => Letter + ":";
    [JsonIgnore] public string Remote => "dg" + Id.ToString("N");
    [JsonIgnore] public string Protocol => Https ? "HTTPS" : "HTTP";
    [JsonIgnore] public string Address => $"{Protocol.ToLowerInvariant()}://{Host}:{Port}{Folder}";
    [JsonIgnore] public string Url => new UriBuilder(Https ? "https" : "http", Host, Port,
        "/" + string.Join("/", Folder.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.EscapeDataString))).Uri.AbsoluteUri.TrimEnd('/') + "/";

    public override string ToString() => Point;

    public void Validate(IEnumerable<Profile> others)
    {
        if (Id == Guid.Empty) throw new DriveException("BadName");
        if (Managed && (!NasId.HasValue || !Enum.IsDefined(Role))) throw new DriveException("BadMode");
        if (Role == GroupRole.Root)
        {
            if (Mode != ConnectionMode.WebDav || !Https || Lan != null || Name != NasName)
                throw new DriveException("BadMode");
        }
        else if (NasId.HasValue && (Mode == ConnectionMode.WebDav || Name != Lan?.Share
            || (Role == GroupRole.Local && Mode != ConnectionMode.Smb)))
            throw new DriveException("BadMode");
        if (NasId == null && (Name.Length is < 1 or > 32 || string.IsNullOrWhiteSpace(Name)
            || Name.Any(char.IsControl) || Name.IndexOfAny("\\/:*?\"<>|,[];=+".ToCharArray()) >= 0
            || Name.EndsWith('.') || Name != Name.Trim()))
            throw new DriveException("BadName");
        if (Letter is < 'D' or > 'Z') throw new DriveException("BadLetter");
        if (!Enum.IsDefined(Mode)) throw new DriveException("BadMode");
        if (Mode != ConnectionMode.WebDav)
        {
            if (Lan == null) throw new DriveException("PairNeeded");
            Lan.Validate();
            if (Mode == ConnectionMode.Smb && ReadOnly) throw new DriveException("SmbReadOnly");
            if (Mode == ConnectionMode.Automatic)
            {
                if (!Https) throw new DriveException("HttpsOnly");
                if (!string.Equals(Folder.TrimEnd('/').Split('/').Last(),Lan.Share,StringComparison.Ordinal))
                    throw new DriveException("ShareMismatch");
            }
        }
        if (Mode != ConnectionMode.Smb && (Host.Length == 0 || Host.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            || Host.IndexOfAny("/\\?#@%".ToCharArray()) >= 0
            || Uri.CheckHostName(Host) == UriHostNameType.Unknown
            || Port is < 1 or > 65535)) throw new DriveException("BadHost");
        if (!Folder.StartsWith('/') || Folder.Contains('\\') || Folder.Any(char.IsControl)
            || Folder.Split('/').Any(s => s is "." or "..") || Folder.Contains("//"))
            throw new DriveException("BadPath");
        if (string.IsNullOrWhiteSpace(User) || User.Any(char.IsControl) || User.Contains(':')
            || Password.Length is 0 or > 2048 || Password.IndexOfAny(['\n','\r','\0']) >= 0)
            throw new DriveException("BadLogin");
        if (MaxGiB is < 1 or > 4096 || AgeHours is < 1 or > 8760) throw new DriveException("BadCache");
        if (others.Any(p => p.Id != Id && (p.Letter == Letter
            || (p.NasId == null && NasId == null && string.Equals(p.Name, Name, StringComparison.OrdinalIgnoreCase)))))
            throw new DriveException("Duplicate");
        if (Mode != ConnectionMode.Smb) _ = Url;
    }

    // An upload left in a cache must never be replayed to a different server, user or folder.
    public bool SameTarget(Profile other) => User == other.User && Lan == other.Lan
        && (Mode == ConnectionMode.Smb ? other.Mode == ConnectionMode.Smb
            : other.Mode != ConnectionMode.Smb && Url == other.Url);

    // Grouped shares can share a name across different NAS. Keep each WinFsp volume unique.
    [JsonIgnore] public string VolumeLabel => Role == GroupRole.Root ? "WebDAV (" + Letter + ")" : NasId == null ? Name :
        new string(Name.Select(c => ",[];=+".Contains(c) ? '_' : c).Take(26).ToArray()) + " (" + Letter + ")";

    public object MountRequest() => new
    {
        fs = Remote + ":", mountPoint = Point, mountType = "cmount",
        mountOpt = new { NetworkMode = true, VolumeName = @"\\Damgowa\" + VolumeLabel },
        vfsOpt = new
        {
            ReadOnly, CacheMode = FullCache ? "full" : "writes",
            CacheMaxSize = (long)MaxGiB << 30, CacheMaxAge = AgeHours * 3_600_000_000_000L,
            WriteBack = 5_000_000_000L, DirPerms = 448, FilePerms = 384
        }
    };
}
