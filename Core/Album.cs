using System.Security.Cryptography;
using System.Text;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JS;

public record Photo(string Name, string Stamp, long Bytes, bool Hidden, bool Tagged=false, EntryKind Kind=EntryKind.Picture)
{
    public bool Picture => Kind==EntryKind.Picture;
    public bool Directory => Kind==EntryKind.Folder;
}
public enum EntryKind { Picture, Folder, Document }
public record Change(Photo Photo, string Target, string Digest, string Temp);

public sealed class Album : IDisposable
{
    static readonly HashSet<string> Types = new(".arw .cr2 .cr3 .nef .nrw .dng .jpg .jpeg .png .tif .tiff .bmp .gif .heic .heif".Split(), StringComparer.OrdinalIgnoreCase);
    readonly string state, journal;
    readonly FileStream lease;
    readonly string device;

    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool GetVolumeNameForVolumeMountPoint(string root, StringBuilder name, uint length);

    string Device()
    {
        if (!OperatingSystem.IsWindows()) return "local-test";
        if (ReadOnly) return "network:"+Folder;
        var name=new StringBuilder(128);
        if (!GetVolumeNameForVolumeMountPoint(Path.GetPathRoot(Folder)!,name,128))
            throw new IOException("로컬 볼륨을 확인할 수 없습니다. 네트워크 경로는 지원하지 않습니다.");
        return $"{name}/{Directory.GetCreationTimeUtc(Folder).Ticks}";
    }

    void VerifyDevice()
    {
        if (ReadOnly || device!=Device()) throw new IOException("저장장치가 변경되었습니다.");
    }
    public bool Custom { get; private set; }
    public bool ReadOnly { get; }
    public List<Photo> Other { get; } = [];
    public string Folder { get; }
    public List<Photo> Order { get; private set; } = [];
    public bool Pending => File.Exists(journal);
    public string PathOf(string name) => Path.Combine(Folder,name);
    public void Dispose() => lease.Dispose();

    static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    static string Digest(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    public Album(string folder, string? home=null)
    {
        Folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        for (var dir = new DirectoryInfo(Folder); dir != null; dir = dir.Parent)
            if ((dir.Attributes & FileAttributes.ReparsePoint)!=0) throw new IOException("연결 폴더는 사용할 수 없습니다.");
        ReadOnly=OperatingSystem.IsWindows() && (Folder.StartsWith(@"\\") || new DriveInfo(Path.GetPathRoot(Folder)!).DriveType==DriveType.Network);
        device=Device();
        home ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"JSPhotoSelect");
        Directory.CreateDirectory(home);
        var key = Path.Combine(home,Hash(Encoding.UTF8.GetBytes(Folder.ToUpperInvariant())));
        state = key+".json";
        journal = key+".pending";
        lease = File.Open(key+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        try { if (!Pending) Refresh(); }
        catch { Dispose(); throw; }
    }

    static void Write<T>(string path,T value)
    {
        var tmp = path+"."+Guid.NewGuid().ToString("N");
        using (var f = File.Open(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            JsonSerializer.Serialize(f,value);
            f.Flush(true);
        }
        File.Move(tmp,path,true);
    }

    static T Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllBytes(path)) ?? throw new InvalidDataException();
    static bool Regular(FileInfo f) => f.Exists && (f.Attributes & FileAttributes.ReparsePoint)==0;
    static Photo Inspect(FileInfo f)
    {
        if (!Regular(f)) throw new IOException(f.Name);
        using var file = f.OpenRead();
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[Math.Min(file.Length,4096)];
        long last = file.Length-buffer.Length;
        foreach (long offset in new[]{0,last/2,last}.Distinct())
        {
            file.Position = offset;
            file.ReadExactly(buffer);
            h.AppendData(buffer);
        }
        var stamp = $"{file.Length}-{f.LastWriteTimeUtc.Ticks}-{Convert.ToHexString(h.GetHashAndReset())}";
        return new(f.Name,stamp,file.Length,f.Name.StartsWith('.') || f.Attributes.HasFlag(FileAttributes.Hidden));
    }

    public void Refresh()
    {
        if (Pending) throw new IOException("이름 변경 복구가 필요합니다.");
        var current = new Dictionary<string,Photo>();
        Other.Clear();
        foreach(var f in Children(Folder))
        {
            var hidden=f.Name.StartsWith('.') || f.Attributes.HasFlag(FileAttributes.Hidden);
            if(f is FileInfo file && Types.Contains(f.Extension))
            {
                try { current.Add(f.Name, Inspect(file)); continue; }
                catch(Exception e) when(e is UnauthorizedAccessException or IOException) { }
            }
            Other.Add(new(f.Name, f.LastWriteTimeUtc.Ticks.ToString(),f is FileInfo info?info.Length:0,hidden,
                Kind:f is DirectoryInfo?EntryKind.Folder:EntryKind.Document));
        }
        List<Photo> restored = [];
        if (File.Exists(state) && Read<Catalog>(state) is var saved && saved.Device==device)
        {
            Custom=saved.Custom;
            foreach (var p in saved.Photos)
                if (current.TryGetValue(p.Name,out var found) && found.Stamp==p.Stamp)
                {
                    restored.Add(found with {Tagged=p.Tagged});
                    current.Remove(p.Name);
                }
        }
        Order = [..restored,..current.Values.OrderBy(p=>p.Name,StringComparer.OrdinalIgnoreCase)];
    }

    public static IEnumerable<FileSystemInfo> Children(string path)
    {
        foreach(var f in new DirectoryInfo(path).EnumerateFileSystemInfos("*",new EnumerationOptions{
            AttributesToSkip=FileAttributes.ReparsePoint|FileAttributes.System, IgnoreInaccessible=false}))
        {
            if(f.Name.StartsWith("._"))continue;
            if(f is DirectoryInfo d)
            {
                try { using var it=d.EnumerateFileSystemInfos().GetEnumerator(); it.MoveNext(); }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException){continue;}
            }
            yield return f;
        }
    }
    public void CheckSource(Photo photo)
    {
        VerifyDevice();
        if(Pending || !Order.Contains(photo) || Inspect(new(PathOf(photo.Name))).Stamp!=photo.Stamp)
            throw new IOException("원본 변경 "+photo.Name);
    }
    record Catalog(string Device,Photo[] Photos,bool Custom=false);

    public void Save(IEnumerable<Photo> photos,bool? custom=null)
    {
        var next = photos.ToList();
        if (Pending || next.Count!=Order.Count || !Order.Select(p=>(p.Name,p.Stamp)).ToHashSet().SetEquals(next.Select(p=>(p.Name,p.Stamp))))
            throw new InvalidOperationException("목록을 새로고침하세요.");
        VerifyDevice();
        Write(state,new Catalog(device,next.ToArray(),custom??Custom));
        Custom=custom??Custom;
        Order = next;
    }

    public static List<Photo> Move(List<Photo> sorted,HashSet<string> selected,int boundary)
    {
        var result = sorted.Where(p=>!selected.Contains(p.Name)).ToList();
        result.InsertRange(sorted.Take(boundary).Count(p=>!selected.Contains(p.Name)),sorted.Where(p=>selected.Contains(p.Name)));
        return result;
    }

    static string Key(string name) => name.Normalize().ToUpperInvariant();
    static void Leaf(string name)
    {
        if (name.Length is 0 or >255 || name.StartsWith("._") || name.EndsWith('.') || name.EndsWith(' ') ||
            name.Any(c=>char.IsControl(c) || "\\/:*?\"<>|".Contains(c)) ||
            Regex.IsMatch(Key(name.Split('.')[0].Trim()),@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(COM|LPT)[0-9¹²³])$"))
            throw new IOException("사용할 수 없는 파일명 "+name);
    }

    public Change[] Preview(IEnumerable<Photo> sorted,string prefix,long start,int digits,string suffix="")
    {
        var list = sorted.ToArray();
        if (Pending || start<0 || digits is <1 or >12 || list.Length is 0 or >10000 ||
            list.Distinct().Count()!=list.Length || list.Except(Order).Any()) throw new IOException("대상 또는 번호 설정을 확인하세요.");
        var names = list.Select(p=>p.Name).ToHashSet();
        var occupied = Directory.EnumerateFileSystemEntries(Folder).Select(x=>Path.GetFileName(x)!)
            .Where(n=>!names.Contains(n)).Select(Key).ToHashSet();
        return list.Select((p,i)=>{
            var target = prefix+checked(start+i).ToString("D"+digits,System.Globalization.CultureInfo.InvariantCulture)+suffix+Path.GetExtension(p.Name);
            Leaf(p.Name);
            Leaf(target);
            if (!occupied.Add(Key(target))) throw new IOException("이름 충돌 "+target);
            var path = PathOf(p.Name);
            if (Inspect(new(path)).Stamp!=p.Stamp) throw new IOException("원본 변경 "+p.Name);
            return new Change(p,target,Digest(path),$".js-{Guid.NewGuid():N}.tmp");
        }).ToArray();
    }

    record Log(Change[] Rows,Photo[] After,string Phase,string Device,bool Custom=false);
    void Check(string name,Change row)
    {
        var path = PathOf(name);
        if (!Regular(new(path)) || Digest(path)!=row.Digest) throw new IOException("파일이 변경되었거나 누락됨 "+name);
    }
    void Shift(string from,string to,Change row)
    {
        Check(from,row);
        VerifyDevice();
        File.Move(PathOf(from),PathOf(to),false);
    }

    public void Rename(Change[] plan,Action<string>? checkpoint=null)
    {
        if (Pending || plan.Length==0 || plan.Select(r=>r.Photo).Except(Order).Any()) throw new IOException("목록을 새로고침하세요.");
        var map = plan.ToDictionary(r=>r.Photo.Name);
        foreach (var r in plan)
        {
            Validate(r);
            Check(r.Photo.Name,r);
            if (Inspect(new(PathOf(r.Photo.Name))).Stamp!=r.Photo.Stamp || File.Exists(PathOf(r.Temp))) throw new IOException(r.Photo.Name);
        }
        var after = Order.Select(p=>map.TryGetValue(p.Name,out var r)?p with {Name=r.Target}:p).ToArray();
        if (after.Select(p=>Key(p.Name)).Distinct().Count()!=after.Length) throw new IOException("이름 충돌");
        VerifyDevice();
        var log = new Log(plan,after,"stage",device,Custom);
        Write(journal,log);
        foreach (var r in plan) { Shift(r.Photo.Name,r.Temp,r); checkpoint?.Invoke("stage"); }
        Write(journal,log with {Phase="install"});
        foreach (var r in plan) { Shift(r.Temp,r.Target,r); checkpoint?.Invoke("install"); }
        foreach (var r in plan) Check(r.Target,r);
        Write(journal,log with {Phase="commit"});
        checkpoint?.Invoke("commit");
        Finish(log);
    }

    static void Validate(Change r)
    {
        Leaf(r.Photo.Name); Leaf(r.Target); Leaf(r.Temp);
        if (!Regex.IsMatch(r.Temp,@"^\.js-[a-f0-9]{32}\.tmp$") || !Types.Contains(Path.GetExtension(r.Photo.Name)) ||
            Path.GetExtension(r.Photo.Name)!=Path.GetExtension(r.Target)) throw new InvalidDataException();
    }
    void Finish(Log log)
    {
        VerifyDevice();
        Write(state,new Catalog(device,log.After,log.Custom));
        File.Delete(journal);
        Refresh();
    }

    // Complete all reverse moves of one phase before starting the next.
    // Keeping each temporary name unique makes cyclic swaps restartable.
    public void Recover(Action? checkpoint=null)
    {
        var log = Read<Log>(journal);
        if (log.Device!=Device()) throw new IOException("원래 저장장치를 연결하세요.");
        foreach (var r in log.Rows) Validate(r);
        if (log.Phase=="commit")
        {
            foreach (var r in log.Rows) Check(r.Target,r);
            Finish(log);
            return;
        }
        if (log.Phase=="install")
        {
            foreach (var r in log.Rows)
            {
                if (!File.Exists(PathOf(r.Temp))) Shift(r.Target,r.Temp,r);
                else Check(r.Temp,r);
                checkpoint?.Invoke();
            }
            Write(journal,log with {Phase="stage"});
        }
        else if (log.Phase!="stage") throw new InvalidDataException();
        foreach (var r in log.Rows)
        {
            if (File.Exists(PathOf(r.Temp))) Shift(r.Temp,r.Photo.Name,r);
            else Check(r.Photo.Name,r);
            checkpoint?.Invoke();
        }
        File.Delete(journal);
        Refresh();
    }
}
