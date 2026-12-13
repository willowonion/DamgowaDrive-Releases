using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Drive.Core;

internal static class SwitchCheck
{
    [DllImport("mpr.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    private static extern uint WNetGetConnectionW(string point,StringBuilder unc,ref uint length);

    private static string Target(string point)
    {
        uint length=2048;
        var result=new StringBuilder((int)length);
        if (WNetGetConnectionW(point,result,ref length)!=0)
            throw new IOException("Windows에서 네트워크 드라이브를 확인할 수 없습니다.");
        return result.ToString().TrimEnd('\\');
    }

    public static int Run(string[] args)
    {
        try
        {
            if (!OperatingSystem.IsWindows() || args.Length!=3 || args[1].Length!=1)
                throw new ArgumentException("Drive.Checks.exe --compare Z sample.bin");
            char letter=char.ToUpperInvariant(args[1][0]);
            var file=args[2];
            if (letter is < 'D' or > 'Z' || file.Length == 0 || file != Path.GetFileName(file)
                || file is "." or ".." || file.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                throw new ArgumentException("공유 폴더 바로 아래에 있는 시험 파일 이름만 입력하세요.");
            var point=letter+":";
            var path=Path.Combine(point+"\\", file);
            byte[] Read()
            {
                using var stream=File.OpenRead(path);
                if (stream.Length == 0) throw new IOException("내용이 있는 시험 파일을 선택하세요.");
                return SHA256.HashData(stream);
            }
            var local=Target(point);
            var parts=local.Split('\\',StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length!=2) throw new IOException("SMB 연결부터 시작하세요.");
            LanBinding.PrivateIp(parts[0]);
            var before=Read();
            Console.WriteLine("1/3  내부 SMB에서 시험 파일을 읽었습니다. 열린 문서를 모두 닫아 주세요.");
            Console.WriteLine("외부 네트워크로 이동하고 앱이 HTTPS WebDAV에 연결된 뒤 Enter를 누르세요.");
            if (Console.ReadLine()==null) return 2;
            var remote=Target(point);
            if (!remote.StartsWith(@"\\Damgowa\",StringComparison.OrdinalIgnoreCase) || !before.SequenceEqual(Read()))
                throw new IOException("WebDAV 전환 또는 파일 해시 대조에 실패했습니다.");
            Console.WriteLine("2/3  같은 문자에서 WebDAV 파일의 SHA-256이 일치합니다.");
            Console.WriteLine("등록한 네트워크로 돌아가 앱에서 SMB 전환을 확인한 뒤 Enter를 누르세요.");
            if (Console.ReadLine()==null) return 2;
            if (!string.Equals(Target(point),local,StringComparison.OrdinalIgnoreCase) || !before.SequenceEqual(Read()))
                throw new IOException("원래 SMB 공유로 복귀하지 못했거나 파일이 다릅니다.");
            Console.WriteLine("3/3  같은 공유 폴더와 문자로 복귀했고 시험 파일이 일치합니다.");
            return 0;
        }
        catch (Exception)
        {
            Console.Error.WriteLine("검사를 완료할 수 없습니다. 연결 방식, 드라이브 문자, 시험 파일 이름과 내용을 확인하세요.");
            return 1;
        }
    }
}
