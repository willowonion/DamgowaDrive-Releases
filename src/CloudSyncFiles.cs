using Microsoft.Win32.SafeHandles;
namespace Drive.Cloud;

internal static unsafe partial class Cf
{
    [StructLayout(LayoutKind.Sequential)]
    struct FileInfoWin
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Creation,Access,Write;
        public uint Volume,SizeHi,SizeLo,Links,IndexHi,IndexLo;
    }
    [DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle file,out FileInfoWin info);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle file,int kind,out long tag,int len);
    [DllImport("cldapi.dll",ExactSpelling=true)]
    static extern int CfGetPlaceholderStateFromAttributeTag(uint attributes,uint tag);
    [DllImport("cldapi.dll",ExactSpelling=true)]
    static extern int CfUpdatePlaceholder(SafeFileHandle file,nint metadata,byte* id,int count,nint ranges,int nr,int flags,nint usn,nint overlapped);
    [DllImport("cldapi.dll",ExactSpelling=true)]
    static extern int CfConvertToPlaceholder(SafeFileHandle file,byte* id,int count,int flags,nint usn,nint overlapped);

    internal sealed record Local(Node? Item,bool Online,bool Clean,long Id,long Length,long Stamp,bool ReadOnly);
    // OPEN_REPARSE_POINT inspects metadata only. An unexpanded NAS tree must not
    // be walked or hydrated just to discover local edits.
    internal static Local? Inspect(string path,string relative,byte[] key,bool directory,SafeFileHandle? open=null)
    {
        using var probe=open==null?CreateFileW(path,0x80,7,0,3,0x02200000,0):null;
        var h=open??probe!;
        if(h.IsInvalid||!GetFileInformationByHandle(h,out var b)||!GetFileInformationByHandleEx(h,9,out long tagInfo,8))
            throw new IOException("local attributes");
        if(((b.Attributes&16)!=0)!=directory||(!directory&&b.Links!=1)||(b.Attributes&(2|4|256))!=0)return null;
        uint tag=(uint)(tagInfo>>32);
        if((b.Attributes&1024)!=0&&(tag&0xffff0fff)!=0x9000001a)return null;
        int flags=CfGetPlaceholderStateFromAttributeTag(b.Attributes,tag);
        if(flags==-1)return null;
        Node? item=null;
        if((flags&1)!=0)
        {
            byte* buf=stackalloc byte[4200];
            if(CfGetPlaceholderInfo(h,0,buf,4200,out int size)<0||size<28)return null;
            int len=*(int*)(buf+24);
            if(len<0||len>4096||len>size-28)return null;
            if(len>0)
            {
                item=Node.Decode(new ReadOnlySpan<byte>(buf+28,len).ToArray(),key);
                if(item.Directory!=directory||item.Relative!=relative)return null;
            }
        }
        if(directory&&item==null)return null;
        return new(item,(flags&32)!=0||(b.Attributes&0x400000)!=0,(flags&8)!=0,
            ((long)b.IndexHi<<32)|b.IndexLo,((long)b.SizeHi<<32)|b.SizeLo,
            ((long)b.Write.dwHighDateTime<<32)|(uint)b.Write.dwLowDateTime,(b.Attributes&1)!=0);
    }
    internal static void MarkUploaded(string path,string rel,byte[] key,Local expected,long serverTime)
    {
        using var h=CreateFileW(path,0x182,1,0,3,0x00200000,0);
        var now=Inspect(path,rel,key,false,h);
        if(now==null||now.Id!=expected.Id||now.Stamp!=expected.Stamp||now.Length!=expected.Length||now.Online)
            throw new IOException("local change");
        byte[] identity=new Node(rel,false,now.Length,serverTime).Encode(key);
        fixed(byte* id=identity)
        {
            int hr=now.Item==null?CfConvertToPlaceholder(h,id,identity.Length,1,0,0)
                :CfUpdatePlaceholder(h,0,id,identity.Length,0,0,2,0,0);
            Check(hr,"탐색기 상태 갱신 실패");
        }
    }
}
