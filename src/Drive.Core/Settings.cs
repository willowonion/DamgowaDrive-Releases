using System.Text.Json.Serialization;

namespace Drive.Core;

public sealed record Settings(List<Profile> Profiles, string Language = "auto", string Appearance = "System",
    string RclonePath = "", bool ExplorerIcon = true, List<SmbNas>? SmbServers = null, bool StartInTray = false)
{
    // Profiles stores standalone connections only. Never duplicate the NAS password in persisted shares.
    [JsonIgnore] public IReadOnlyList<SmbNas> Servers => SmbServers ?? (IReadOnlyList<SmbNas>)Array.Empty<SmbNas>();

    public List<Profile> Expand()
    {
        var result = new List<Profile>(Profiles);
        if (Profiles.Any(p => p.NasId != null)) throw new DriveException("BadMode");
        var ids = new HashSet<Guid>(Profiles.Select(p => p.Id));
        if (ids.Count != Profiles.Count) throw new DriveException("Duplicate");
        var servers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var nas in Servers)
        {
            if (!ids.Add(nas.Id) || !servers.Add(nas.Ip)) throw new DriveException("NasExists");
            nas.Validate();
            if (nas.RootDrive != null)
            {
                if (!ids.Add(nas.RootDrive.Id)) throw new DriveException("Duplicate");
                result.Add(nas.RootProfile());
            }
            foreach (var entry in nas.Shares)
            {
                if (!ids.Add(entry.Id)) throw new DriveException("DuplicateShare");
                if (entry.Letter.HasValue) result.Add(nas.ProfileFor(entry));
            }
        }
        foreach (var p in result) p.Validate(result);
        return result;
    }

    public Settings ReplaceServer(Guid? previous, SmbNas? next)
    {
        var list = Servers.ToList();
        if (previous != null)
        {
            int index = list.FindIndex(s => s.Id == previous);
            if (index < 0 || (next != null && next.Id != previous)) throw new DriveException("BadMode");
            if (next == null) list.RemoveAt(index);
            else list[index] = next;
        }
        else if (next != null) list.Add(next);
        var changed = this with { SmbServers = list };
        changed.Expand();
        return changed;
    }
}

public sealed record RootDrive(Guid Id, char Letter);

public sealed record NasShare(Guid Id, string Name, char? Letter);

public sealed record SmbNas(Guid Id, string Name, string Ip, Guid Network, string Mac, string User,
    string Password, bool AutoConnect, bool AutoReconnect, List<NasShare> Shares, GroupDav? WebDav = null, RootDrive? RootDrive = null)
{
    public override string ToString() => $"{Name}  ·  {Ip}";
    public LanBinding Binding(string share) => new(Ip, Network, Mac, share);

    public void Validate()
    {
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(Name) || Name.Length > 32 ||
            Name != Name.Trim() || Name.Any(char.IsControl)) throw new DriveException("BadName");
        if (Shares.Count == 0) throw new DriveException("NeedShare");
        WebDav?.Validate();
        if (RootDrive != null)
        {
            if (WebDav == null || RootDrive.Id == Guid.Empty) throw new DriveException("BadMode");
            if (RootDrive.Letter is < 'D' or > 'Z') throw new DriveException("BadLetter");
            if (Shares.All(x => x.Letter == null)) throw new DriveException("PickLocal");
            if (Shares.Any(x => x.Letter == RootDrive.Letter)) throw new DriveException("RootCollision");
        }
        ValidateLogin(User, Password);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in Shares)
        {
            if (s.Id == Guid.Empty || !names.Add(s.Name)) throw new DriveException("DuplicateShare");
            Binding(s.Name).Validate();
            if (s.Letter is < 'D' or > 'Z') throw new DriveException("BadLetter");
        }
    }

    public static void ValidateLogin(string user, string password)
    {
        if (string.IsNullOrWhiteSpace(user) || user.Length > 256 || user.Any(char.IsControl) ||
            user.Contains(':') || password.Length is 0 or > 2048 ||
            password.IndexOfAny(['\r','\n','\0']) >= 0) throw new DriveException("BadLogin");
    }

    public bool CanReuse(string user, LanBinding binding) =>
        User == user && Ip == binding.Ip && binding.Matches(Network, Mac);

    public bool CanReuse(string user, LanBinding binding, GroupDav? target) =>
        CanReuse(user,binding) && (target == null || target == WebDav);

    // A disabled row has no drive VM, but its old cache must also stay with the original target.
    public SmbNas IsolateChangedTargets(SmbNas? old)
    {
        if (old == null) return this;
        var prior = old.Shares.ToDictionary(s => s.Id);
        NasShare Isolate(NasShare share)
        {
            if (!prior.TryGetValue(share.Id,out var before)) return share;
            var x = old.ProfileFor(before with { Letter = 'Z' });
            var y = ProfileFor(share with { Letter = 'Z' });
            return x.SameTarget(y) ? share : share with { Id = Guid.NewGuid() };
        }
        var root = RootDrive;
        if (root != null && old.RootDrive != null &&
            (old.User != User || old.WebDav != WebDav || old.Network != Network || old.Ip != Ip || old.Mac != Mac))
            root = root with { Id = Guid.NewGuid() };
        return this with { Shares = Shares.Select(Isolate).ToList(), RootDrive = root };
    }

    public Profile RootProfile()
    {
        if (RootDrive == null || WebDav == null) throw new DriveException("BadMode");
        return new Profile(RootDrive.Id,Name,WebDav.Host,WebDav.Port,true,WebDav.Root,User,Password,
            RootDrive.Letter,AutoConnect,false,false,10,24,AutoReconnect)
            { NasId = Id, NasName = Name, Role = GroupRole.Root };
    }

    public Profile ProfileFor(NasShare share) => RootDrive != null ?
        new Profile(share.Id,share.Name,"",0,true,"/",User,Password,share.Letter ?? throw new DriveException("BadLetter"),
            AutoConnect,false,false,10,24,AutoReconnect,ConnectionMode.Smb,Binding(share.Name))
            { NasId = Id, NasName = Name, Role = GroupRole.Local } :
        new Profile(share.Id, share.Name, WebDav?.Host ?? "",
        WebDav?.Port ?? 0, true, WebDav?.Folder(share.Name) ?? "/", User, Password,
        share.Letter ?? throw new DriveException("BadLetter"), AutoConnect, false, false, 10, 24,
        AutoReconnect, WebDav == null ? ConnectionMode.Smb : ConnectionMode.Automatic, Binding(share.Name))
        { NasId = Id, NasName = Name };

    public static char? SuggestLetter(string share, IEnumerable<char> unavailable)
    {
        var taken = unavailable.ToHashSet();
        if (share.Length != 0 && char.ToUpperInvariant(share[0]) is >= 'D' and <= 'Z' and var first
            && !taken.Contains(first)) return first;
        for (char c = 'Z'; c >= 'D'; --c) if (!taken.Contains(c)) return c;
        return null;
    }

    public static bool VisibleFolder(string? name, uint type)
    {
        if (string.IsNullOrWhiteSpace(name) || (type & 0x800000ff) != 0 || name.EndsWith('$')) return false;
        try { LanBinding.ValidateShare(name); return true; }
        catch (DriveException) { return false; }
    }
}
