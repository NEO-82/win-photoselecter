using System.Buffers.Binary;
using System.Globalization;
using System.Text;
namespace JS;

// Parse only bounded classic TIFF metadata. Never pass a sensor strip to WIC.
public sealed record SonyPreview(int Orientation,int Offset,int Length,DateTime? Captured)
{
    public static SonyPreview? Read(Stream file)
    {
        try{
            var header=new byte[(int)Math.Min(file.Length,65536)];
            file.Position=0;file.ReadExactly(header);
            if(header.Length<8 || header[0]!=header[1] || header[0] is not (73 or 77))return null;
            bool le=header[0]==73;
            int Short(int i)=>le?BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(i)):BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(i));
            int Long(int i)=>le?BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(i)):BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(i));
            if(Short(2)!=42)return null;
            int Find(int dir,int tag)
            {
                if(dir<8 || dir>header.Length-2)return 0;
                int count=Short(dir);
                if(count>1024 || dir+2+count*12>header.Length)return 0;
                for(int i=dir+2;i<dir+2+count*12;i+=12)
                    if(Short(i)==tag)return i;
                return 0;
            }
            int Scalar(int dir,int tag)
            {
                int i=Find(dir,tag);
                if(i==0 || Long(i+4)!=1)return 0;
                return Short(i+2) switch {3=>Short(i+8),4=>Long(i+8),_=>0};
            }
            var root=Long(4);
            var exif=Scalar(root,0x8769);
            string Text(int tag)
            {
                int i=Find(exif,tag);
                if(i==0 || Short(i+2)!=2)return "";
                int len=Long(i+4),pos=len<=4?i+8:Long(i+8);
                if(len is <1 or >32 || pos<0 || pos>header.Length-len)return "";
                return Encoding.ASCII.GetString(header,pos,len).TrimEnd('\0',' ');
            }
            var tag=Text(0x9003)==""?0x9004:0x9003;
            DateTime? date=null;
            if(DateTime.TryParseExact(Text(tag),"yyyy:MM:dd HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out var dt)){
                var fraction=Text(tag==0x9003?0x9291:0x9292);
                var offset=Text(tag==0x9003?0x9011:0x9012);
                if(int.TryParse(fraction.PadRight(7,'0')[..7],NumberStyles.None,CultureInfo.InvariantCulture,out int ticks))dt=dt.AddTicks(ticks);
                if(offset.Length==6 && offset[0] is '+' or '-' && TimeSpan.TryParseExact(offset[1..],@"hh\:mm",CultureInfo.InvariantCulture,out var span))
                    dt=offset[0]=='+'?dt-span:dt+span;
                date=dt;
            }
            return new(Scalar(root,0x112),Scalar(root,0x201),Scalar(root,0x202),date);
        }catch(ArgumentOutOfRangeException){return null;}
        finally{file.Position=0;}
    }
    public MemoryStream? Open(Stream file)
    {
        if(Length is <4 or >16777216 || Offset<8 || Offset>file.Length-Length)return null;
        file.Position=Offset;
        var data=new byte[Length];file.ReadExactly(data);
        if(data[0]==255 && data[1]==216 && data[2]==255 && data[^2]==255 && data[^1]==217)return new MemoryStream(data,false);
        file.Position=0;return null;
    }
}
