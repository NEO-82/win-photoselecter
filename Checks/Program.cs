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
    var source=root.CreateSubdirectory("source");
    source.CreateSubdirectory("folder");
    foreach(var file in new[]{"P10.jpg","P2.jpg","P1.jpg","notes.txt","report.zip",".hidden.png"})
        File.WriteAllText(Path.Combine(source.FullName,file),file);
    var home=root.CreateSubdirectory("state");
    using(var mixed=new Album(source.FullName,home.FullName))
    {
        Assert(mixed.Other.Count==3 && mixed.Other.Count(x=>x.Directory)==1 && mixed.Order.Count==4);
        Assert(mixed.Order.Count(x=>x.Hidden)==1);
        var changed=Album.Move(mixed.Order,["P2.jpg","P10.jpg"],0);
        mixed.Save(changed.Select(p=>p with{Tagged=p.Name=="P2.jpg"}),true);
        Rejected(()=>mixed.Preview(mixed.Other,"KJG",1,4));
    }
    using(var restored=new Album(source.FullName,home.FullName))
    {
        Assert(restored.Custom && restored.Order.Single(x=>x.Tagged).Name=="P2.jpg");
        Assert(restored.Order.Take(2).All(x=>x.Name is "P2.jpg" or "P10.jpg"));
        var victim=restored.Order[0];
        File.WriteAllText(restored.PathOf(victim.Name),"replacement");
        Rejected(()=>restored.CheckSource(victim));
    }
    Console.WriteLine("PASS mixed folder, custom order, tags, replacement guard");
    var destination=root.CreateSubdirectory("destination");
    Transfer.Copy(source.FullName,destination.FullName,default);
    Assert(File.ReadAllText(Path.Combine(destination.FullName,"source","notes.txt"))=="notes.txt");
    Assert(Directory.Exists(Path.Combine(destination.FullName,"source","folder")));
    Rejected(()=>Transfer.Copy(source.FullName,destination.FullName,default));
    Rejected(()=>Transfer.Copy(source.FullName,Path.Combine(source.FullName,"folder"),default));
    try{Transfer.Copy(Path.Combine(source.FullName,"notes.txt"),destination.FullName,new CancellationToken(true));throw new Exception("cancel");}
    catch(OperationCanceledException){}
    Console.WriteLine("PASS recursive copy, collision, recursion, cancellation");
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
    var subsetFolder=root.CreateSubdirectory("subset").FullName;
    foreach(var name in new[]{"A.JPG","B.JPG","C.JPG","D.JPG"})
        File.WriteAllText(Path.Combine(subsetFolder,name),name);
    using(var initial=new Album(subsetFolder,root.FullName))
    {
        var shifted=Album.Move(initial.Order,["B.JPG","D.JPG"],0);
        initial.Save(shifted);
        initial.Rename(initial.Preview(shifted.Take(2),"선택",7,2,"_♡"));
        Assert(File.ReadAllText(initial.PathOf("선택07_♡.JPG"))=="B.JPG");
        Assert(File.ReadAllText(initial.PathOf("선택08_♡.JPG"))=="D.JPG");
        Assert(File.ReadAllText(initial.PathOf("A.JPG"))=="A.JPG");
    }
    File.Delete(Path.Combine(subsetFolder,"A.JPG"));
    File.WriteAllText(Path.Combine(subsetFolder,"0.JPG"),"added");
    using(var restored=new Album(subsetFolder,root.FullName))
    {
        Assert(restored.Order.Select(p=>p.Name).SequenceEqual(["선택07_♡.JPG","선택08_♡.JPG","C.JPG","0.JPG"]));
        var rows=restored.Preview(restored.Order,"X",1,1);
        try { restored.Rename(rows,_=>throw new OperationCanceledException()); }
        catch(OperationCanceledException) {}
        File.WriteAllText(restored.PathOf(rows[0].Temp),"tampered");
        Rejected(()=>restored.Recover());
        Assert(restored.Pending && !File.Exists(restored.PathOf(rows[0].Photo.Name)));
    }
    Console.WriteLine("PASS selected rename, add/delete, tampered recovery");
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
