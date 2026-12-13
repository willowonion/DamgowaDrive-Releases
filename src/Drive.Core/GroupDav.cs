using System.Text.Json;

namespace Drive.Core;

// The root is always a collection, never a template or a fallback for a missing share.
public sealed record GroupDav(string Host, int Port, string Root)
{
    public static GroupDav Create(string host, int port, string root)
    {
        host = host.Trim();
        root = root.Trim();
        if (root.Length == 0) root = "/";
        var item = new GroupDav(host,port,root.EndsWith('/') ? root : root + "/");
        item.Validate();
        return item;
    }

    public void Validate()
    {
        if (Host.Length is 0 or > 255 || Host.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            || Host.IndexOfAny("/\\?#@%".ToCharArray()) >= 0 || Uri.CheckHostName(Host) == UriHostNameType.Unknown
            || Port is < 1 or > 65535) throw new DriveException("BadHost");
        if (Root.Length > 1024 || !Root.StartsWith('/') || !Root.EndsWith('/') || Root.Contains("//")
            || Root.Contains('\\') || Root.Any(char.IsControl) || Root.Split('/').Any(s => s is "." or ".."))
            throw new DriveException("BadPath");
    }

    public string Folder(string name)
    {
        Validate();
        LanBinding.ValidateShare(name);
        return Root + name + "/";
    }

    public Profile Probe(string user, string password)
    {
        Validate();
        var p = new Profile(Guid.NewGuid(),"WebDAV",Host,Port,true,Root,user,password,
            'Z',false,true,false,10,24);
        p.Validate([]);
        return p;
    }

    public static string ParentOf(string path, string share)
    {
        string trimmed = path.Trim().TrimEnd('/');
        if (trimmed.Length == 0) return "/";
        if (share.Length > 0 && trimmed.EndsWith("/" + share,StringComparison.Ordinal))
            return trimmed[..^share.Length];
        return trimmed + "/";
    }

    public static string[] ReadDirectories(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json,new JsonDocumentOptions { MaxDepth = 12 });
            if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new DriveException("BrowseFailed");
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (!item.TryGetProperty("IsDir",out var dir) || dir.ValueKind != JsonValueKind.True ||
                    !item.TryGetProperty("Name",out var name) || name.ValueKind != JsonValueKind.String) continue;
                var text = name.GetString()!;
                if (!SmbNas.VisibleFolder(text,0)) continue;
                // Only direct, Windows-compatible children of the configured collection.
                if (item.TryGetProperty("Path",out var path) && path.GetString() != text) continue;
                names.Add(text);
                if (names.Count > 1000) throw new DriveException("TooManyFolders");
            }
            return names.OrderBy(n => n,StringComparer.CurrentCultureIgnoreCase).ToArray();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        { throw new DriveException("BrowseFailed"); }
    }
}
