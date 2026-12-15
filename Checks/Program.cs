using JS;
using System.Diagnostics;
using System.Reflection;

static void Assert(bool ok) { if (!ok) throw new Exception("assertion failed"); }
static void Rejected(Action action) { try { action(); } catch(IOException){ return; } throw new Exception("unsafe operation accepted"); }
if (args.Length>0)
{
    using var child = new Album(args[0],args[1]);
    int left=int.Parse(args[2]);
    void Stop() { if (--left==0) Environment.Exit(73); }
    if (child.Pending) child.Recover(Stop);
    else child.Rename(child.Preview(child.Order,"신부",1,1),_=>Stop());
    return;
}
var root=Directory.CreateTempSubdirectory();
try
{
    for (int step=0;step<=5;step++)
    {
        var dir=root.CreateSubdirectory(step.ToString()).FullName;
        string PathOf(string n)=>Path.Combine(dir,n);
        void Crash(int n)
        {
            using var proc=Process.Start(new ProcessStartInfo("dotnet"){
                ArgumentList={Assembly.GetExecutingAssembly().Location,dir,root.FullName,n.ToString()},UseShellExecute=false
            })!;
            proc.WaitForExit();
            Assert(proc.ExitCode==73);
        }
        File.WriteAllText(PathOf("신부1.JPG"),"a");
        File.WriteAllText(PathOf("신부2.JPG"),"b");
        File.WriteAllText(PathOf("._1.JPG"),"metadata");
        File.WriteAllText(PathOf("z.txt"),"other");
        using (var a=new Album(dir,root.FullName))
        {
            Assert(a.Order.Count==2);
            var moved=Album.Move(a.Order,["신부2.JPG"],0);
            moved[0]=moved[0] with {Tagged=true};
            a.Save(moved);
            Rejected(()=>a.Preview([a.Order[0]],"신부",1,1));
            Rejected(()=>a.Preview(a.Order,"CON.",1,1));
            Rejected(()=>a.Preview(a.Order,"../",1,1));
            if(step==0) a.Rename(a.Preview(a.Order,"신부",1,1));
        }
        if(step>0) Crash(step);
        if(step==4) Crash(1);
        using var resumed=new Album(dir,root.FullName);
        Assert(resumed.Pending==(step>0));
        if(resumed.Pending) resumed.Recover();
        bool committed=step is 0 or 5;
        Assert(File.ReadAllText(PathOf("신부1.JPG"))==(committed?"b":"a"));
        Assert(File.ReadAllText(PathOf("신부2.JPG"))==(committed?"a":"b"));
        Assert(resumed.Order.First().Tagged && resumed.Order.First().Name==(committed?"신부1.JPG":"신부2.JPG"));
        Assert(Directory.GetFiles(dir).Length==4 && File.ReadAllText(PathOf("._1.JPG"))=="metadata");
        Console.WriteLine($"PASS swap/restart {step}");
    }
    var folder=root.CreateSubdirectory("bulk").FullName;
    for(int i=0;i<3000;i++) File.WriteAllText(Path.Combine(folder,$"{i:D4}.ARW"),i.ToString());
    using var bulk=new Album(folder,root.FullName);
    bulk.Save(Album.Move(bulk.Order,["2000.ARW","2999.ARW"],0));
    var plan=bulk.Preview(bulk.Order,"KJG",1,4);
    bulk.Rename(plan);
    for(int i=0;i<3000;i++) Assert(File.ReadAllText(bulk.PathOf(plan[i].Target))==int.Parse(Path.GetFileNameWithoutExtension(plan[i].Photo.Name)).ToString());
    Assert(bulk.Order[0].Name=="KJG0001.ARW" && File.ReadAllText(bulk.PathOf("KJG0002.ARW"))=="2999");
    Console.WriteLine("PASS 3000 synthetic files");
    var subset=bulk.Preview([bulk.Order[0]],"test",1,1);
    File.WriteAllText(bulk.PathOf("test1.ARW"),"external");
    Rejected(()=>bulk.Rename(subset));
    bulk.Recover();
    Assert(File.ReadAllText(bulk.PathOf("test1.ARW"))=="external");
    File.WriteAllText(bulk.PathOf(subset[0].Photo.Name),"replacement");
    Rejected(()=>bulk.Rename(subset));
    Assert(!bulk.Pending);
    Console.WriteLine("PASS collision and replacement");
}
finally { root.Delete(true); }
