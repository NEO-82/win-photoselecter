using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace JS;

static class Pictures
{
    static readonly SemaphoreSlim workers = new(3);
    static readonly Dictionary<(string,string,int),BitmapSource> cache=[];
    // All cache access is dispatched by the WPF caller. Only decoding leaves the dispatcher.
    static readonly Dictionary<(string,string),string> dimensions=[];
    public static string Dimensions(string path,Photo photo)=>dimensions.GetValueOrDefault((path,photo.Stamp),"");
    static readonly LinkedList<(string,string,int)> lru=new();
    static readonly Dictionary<(string,string,int),LinkedListNode<(string,string,int)>> nodes=[];
    static long bytes;
    static long Cost(BitmapSource b)=>(long)b.PixelWidth*b.PixelHeight*Math.Max(4,b.Format.BitsPerPixel/8);

    public static async Task<BitmapSource?> Load(string path, Photo photo,int width,CancellationToken token)
    {
        var key=(path,photo.Stamp,width);
        try
        {
            token.ThrowIfCancellationRequested();
            if(cache.TryGetValue(key,out var ready))
            {
                lru.Remove(nodes[key]);lru.AddLast(nodes[key]);return ready;
            }
            await workers.WaitAsync(token);
            try
            {
                if(cache.TryGetValue(key,out var hit)) return hit;
                var (bitmap,dimensionsText)=await Task.Run(()=>Decode(path,width,token),token);
                token.ThrowIfCancellationRequested();
                if(dimensions.Count>20000)dimensions.Clear();
                dimensions[(path,photo.Stamp)]=dimensionsText;
                const long limit=384L<<20;
                if(Cost(bitmap)<=limit)
                {
                    while(bytes+Cost(bitmap)>limit)
                    {
                        var older=lru.First!.Value;lru.RemoveFirst();nodes.Remove(older);
                        bytes-=Cost(cache[older]);
                        cache.Remove(older);
                    }
                    if(cache.TryAdd(key,bitmap)) {bytes+=Cost(bitmap);nodes[key]=lru.AddLast(key);}
                }
                return bitmap;
            }
            finally { workers.Release(); }
        }
        catch(Exception e) when(e is not OutOfMemoryException) { return null; }
    }

    public static DateTime? Capture(string path)
    {
        try
        {
            using var stream=File.OpenRead(path);
            if(Path.GetExtension(path).Equals(".arw",StringComparison.OrdinalIgnoreCase) && SonyPreview.Read(stream)?.Captured is {} taken)return taken;
            var frame=BitmapFrame.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
            return (frame.Metadata as BitmapMetadata)?.DateTaken is string date && DateTime.TryParse(date,out var value)?value:null;
        }
        catch(Exception e) when(e is not OutOfMemoryException) { return null; }
    }

    static (BitmapSource,string) Decode(string path,int width,CancellationToken token)
    {
        using var file=File.OpenRead(path);
        var ext=Path.GetExtension(path).ToLowerInvariant();
        var sony=ext==".arw"?SonyPreview.Read(file):null;
        using var embedded=ext switch {
            ".arw" when width>0=>sony?.Open(file)??Extract(file,token),
            ".arw" or ".cr2" or ".cr3" or ".nef" or ".nrw" or ".dng"=>Extract(file,token),
            _=>null
        };
        Stream source=(Stream?)embedded??file;
        var frame=BitmapFrame.Create(source,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
        var orientation=1;
        try {
            if(frame.Metadata is BitmapMetadata meta)
                orientation=Convert.ToInt32(meta.GetQuery("/app1/ifd/{ushort=274}")??meta.GetQuery("/ifd/{ushort=274}")??1);
        } catch(NotSupportedException) {}
        if(sony?.Orientation is >=1 and <=8)orientation=sony.Orientation;
        var size=frame.PixelWidth;
        var height=frame.PixelHeight;
        if((long)size*height>150_000_000)throw new InvalidDataException();
        source.Position=0;
        var image=new BitmapImage();
        image.BeginInit();
        image.StreamSource=source;
        image.CacheOption=BitmapCacheOption.OnLoad;
        if(width>0 && Math.Max(size,height)>width)
        {
            if(size>height)image.DecodePixelWidth=width;
            else image.DecodePixelHeight=width;
        }
        image.Rotation=orientation switch {3=>Rotation.Rotate180,6=>Rotation.Rotate90,8=>Rotation.Rotate270,_=>Rotation.Rotate0};
        image.EndInit();
        image.Freeze();
        return (image,orientation is 6 or 8?$"{height} × {size}":$"{size} × {height}");
    }

    // Bounded fallback scan. Never pass a RAW stream to the full pixel decoder.
    static MemoryStream Extract(FileStream file,CancellationToken token)
    {
        file.Position=0;
        var lengthToRead=(int)Math.Min(file.Length,32L<<20);
        var rented=System.Buffers.ArrayPool<byte>.Shared.Rent(lengthToRead);
        try
        {
        var buffer=rented.AsSpan(0,lengthToRead);
        for(int offset=0;offset<buffer.Length;offset+=1048576){
            token.ThrowIfCancellationRequested();
            file.ReadExactly(buffer.Slice(offset, Math.Min(1048576,buffer.Length-offset)));
        }
        int best=0,length=0;
        for(int i=0;i<buffer.Length-3;i++)
        {
            if((i&65535)==0) token.ThrowIfCancellationRequested();
            if(buffer[i]!=255 || buffer[i+1]!=216 || buffer[i+2]!=255) continue;
            int pos=i+2;
            while(pos+4<buffer.Length && buffer[pos]==255)
            {
                byte marker=buffer[pos+1];
                if(marker==218)
                {
                    int end=buffer[(pos+2)..].IndexOf((ReadOnlySpan<byte>)[255,217]);
                    if(end>=0 && pos+4+end-i>length) (best,length)=(i,pos+4+end-i);
                    break;
                }
                var count=buffer[pos+2]*256+buffer[pos+3];
                if(count<2) break;
                pos+=count+2;
            }
        }
        if(length==0) throw new InvalidDataException();
        return new MemoryStream(buffer.Slice(best,length).ToArray(),false);
        }
        finally {System.Buffers.ArrayPool<byte>.Shared.Return(rented);}
    }
}
