using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Drive.Core;

public sealed class Rclone(string executable, bool verifyOnUse = false)
{
    private bool needsVersionCheck = verifyOnUse;
    public string Executable { get; } = Path.GetFullPath(executable);

    public ProcessStartInfo Command(params string[] args)
    {
        var si = new ProcessStartInfo(Executable)
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true,
            RedirectStandardOutput = true, RedirectStandardInput = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(Executable)!
        };
        foreach (var key in si.Environment.Keys.Where(x =>
            x.StartsWith("RCLONE_", StringComparison.OrdinalIgnoreCase)).ToArray())
            si.Environment.Remove(key);
        foreach (var arg in args) si.ArgumentList.Add(arg);
        si.ArgumentList.Add("--config");
        si.ArgumentList.Add(""); // rclone's in-memory config. Never read or overwrite the user's config.
        si.ArgumentList.Add("--ask-password=false");
        return si;
    }

    public static void Configure(ProcessStartInfo si, Profile p, string obscured)
    {
        string prefix = "RCLONE_CONFIG_" + p.Remote.ToUpperInvariant() + "_";
        si.Environment[prefix + "TYPE"] = "webdav";
        si.Environment[prefix + "VENDOR"] = "other";
        si.Environment[prefix + "URL"] = p.Url;
        si.Environment[prefix + "USER"] = p.User;
        si.Environment[prefix + "PASS"] = obscured;
    }

    private static async Task<string> RunAsync(ProcessStartInfo si, string? input, int seconds, bool capture, int maxChars = 4096)
    {
        using var process = Process.Start(si) ?? throw new DriveException("MissingRclone");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        var token = timeout.Token;
        try
        {
            // Output may contain private file names. Only keep a bounded diagnostic prefix in memory.
            var stdout = DrainAsync(process.StandardOutput, capture ? maxChars : 0, token);
            var stderr = DrainAsync(process.StandardError, 8192, token);
            if (input != null) await process.StandardInput.WriteLineAsync(input.AsMemory(), token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(token);
            await Task.WhenAll(stdout, stderr);
            if (process.ExitCode != 0)
            {
                throw new DriveException(Failure(await stderr));
            }
            return (await stdout).Trim();
        }
        finally
        {
            // Only version, obscure and the read-only listing are short-lived.
            if (!process.HasExited) process.Kill();
        }
    }

    // Classify without displaying or logging the original message, which may contain private paths.
    public static string Failure(string message)
    {
        var error = message.ToLowerInvariant();
        bool Has(params string[] words) => words.Any(w => error.Contains(w, StringComparison.Ordinal));
        if (Has("certificate", "x509:", "cert_e_", "sec_e_"))
        {
            if (Has("expired", "not yet valid", "validity period", "cert_e_expired")) return "TlsDate";
            if (Has("ip sans", "valid for", "name mismatch", "cn_no_match", "doesn't match",
                    "does not match", "wrong_principal", "legacy common name")) return "TlsName";
            if (Has("unknown authority", "unknown ca", "untrusted", "not trusted", "self-signed",
                    "self signed", "issuer certificate", "certificate chain")) return "TlsTrust";
            return "Tls";
        }
        if (Has("http response to https", "first record does not look like a tls handshake"))
            return "TlsPort";
        if (Has("unauthorized","forbidden") || Regex.IsMatch(error, @"(?<![\d:])40[13]\b")) return "Auth";
        if (Has("directory not found") || Regex.IsMatch(error, @"(?<![\d:])404\b")) return "NoFolder";
        if (Has("timeout","deadline exceeded")) return "Timeout";
        return "ServerError";
    }

    private static async Task<string> DrainAsync(StreamReader reader, int limit, CancellationToken token)
    {
        var buffer = new char[4096];
        var result = new StringBuilder();
        int n;
        while ((n = await reader.ReadAsync(buffer.AsMemory(), token)) > 0)
            result.Append(buffer, 0, Math.Min(n, limit - result.Length));
        return result.ToString();
    }

    public async Task<Version> VersionAsync()
    {
        var value = await RunAsync(Command("version"), null, 8, true);
        var match = Regex.Match(value, @"^rclone v(\d+\.\d+\.\d+)", RegexOptions.CultureInvariant);
        if (!Version.TryParse(match.Groups[1].Value, out var version))
            throw new DriveException("MissingRclone");
        return version;
    }

    private async Task<string> PrepareAsync(Profile p)
    {
        p.Validate([]);
        if (p.Mode == ConnectionMode.Smb) throw new DriveException("BadMode");
        if (needsVersionCheck)
        {
            if (await VersionAsync() < new Version(1,76,0)) throw new DriveException("MissingRclone");
            needsVersionCheck = false;
        }
        var encoded = await RunAsync(Command("obscure", "-"), p.Password, 10, true);
        if (encoded.Length == 0) throw new DriveException("BadLogin");
        return encoded;
    }

    public async Task<string[]> BrowseAsync(Profile p)
    {
        var encoded = await PrepareAsync(p);
        var info = Command("lsjson", p.Remote + ":", "--dirs-only", "--max-depth", "1", "--no-modtime",
            "--no-mimetype", "--retries", "1", "--low-level-retries", "1", "--contimeout", "8s", "--timeout", "15s");
        Configure(info,p,encoded);
        const int bound = 1024 * 1024;
        var text = await RunAsync(info,null,25,true,bound + 1);
        if (text.Length > bound) throw new DriveException("TooManyFolders");
        return GroupDav.ReadDirectories(text);
    }

    public async Task<string> TestAsync(Profile p)
    {
        var encoded = await PrepareAsync(p);
        var info = Command("lsf", p.Remote + ":", "--dirs-only", "--max-depth", "1",
            "--retries", "1", "--low-level-retries", "1", "--contimeout", "8s", "--timeout", "15s");
        Configure(info, p, encoded);
        await RunAsync(info, null, 25, false);
        return encoded;
    }
}
