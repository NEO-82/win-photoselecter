using System.Security.Cryptography;
namespace JS;

public static class Transfer
{
    static void Safe(string path)
    {
        for(string? p=path;p!=null;p=Path.GetDirectoryName(p))
            if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("연결 파일과 폴더는 제외하세요. "+p);
    }
    public static void Copy(string source,string destination,CancellationToken token)
    {
        var src=Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        var dest=Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        Safe(src);Safe(dest);
        if(Path.GetFileName(src)=="" || (dest+"\\").StartsWith(src+"\\",StringComparison.OrdinalIgnoreCase)
            || (dest+"/").StartsWith(src+"/",StringComparison.OrdinalIgnoreCase))throw new IOException("자기 자신으로 복사할 수 없습니다.");
        var target=Path.Combine(dest,Path.GetFileName(src));
        if(Path.Exists(target))throw new IOException("같은 이름이 있습니다. "+target);
        token.ThrowIfCancellationRequested();
        if(Directory.Exists(src))
        {
            Directory.CreateDirectory(target);
            foreach(var child in Directory.EnumerateFileSystemEntries(src))Copy(child,target,token);
            Directory.SetLastWriteTimeUtc(target,Directory.GetLastWriteTimeUtc(src));
            return;
        }
        var tmp=Path.Combine(dest,".js-copy-"+Guid.NewGuid().ToString("N")+".tmp");
        using var input=File.OpenRead(src);
        File.Copy(src,tmp,false);
        try{
            token.ThrowIfCancellationRequested();
            using(var output=File.OpenRead(tmp))
                if(!SHA256.HashData(input).SequenceEqual(SHA256.HashData(output)))throw new IOException("검증 실패 "+src);
            token.ThrowIfCancellationRequested();
            File.Move(tmp,target,false);
        }catch{File.Delete(tmp);throw;}
    }
}
