using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Diagnostics;

namespace JS;
public partial class MainWindow
{
    async Task Gallery(string root)
    {
        // Test fixtures and catalog are private to this run.
        var evidence=Directory.CreateDirectory(Path.Combine(root,"captures")).FullName;
        void Report(string msg)=>File.AppendAllText(Path.Combine(evidence,"results.txt"),msg+Environment.NewLine);
        async Task Capture(string name,FrameworkElement? element=null)
        {
            element??=(FrameworkElement)Content;
            await Task.Delay(350);element.UpdateLayout();
            var png=new PngBitmapEncoder();
            var image=new RenderTargetBitmap((int)element.ActualWidth,(int)element.ActualHeight,96,96,PixelFormats.Pbgra32);
            image.Render(element);png.Frames.Add(BitmapFrame.Create(image));
            using var file=File.Create(Path.Combine(evidence,name+".png"));png.Save(file);
        }
        static void Check(bool value,string text){if(!value)throw new InvalidDataException(text);}
        async Task Wait(Func<bool> check,string message)
        {
            for(int n=0;n<300 && !check();n++)await Task.Delay(50);
            Check(check(),message);
        }
        Width=1160;Height=720;
        foreach(var (name,count) in new[]{("documents",0),("mixed",2),("raw100",100),("raw5000",5000)})
        {
            var watch=Stopwatch.StartNew();
            thumbs.Cancel();thumbs=new();album?.Dispose();
            album=await Task.Run(()=>new Album(Path.Combine(root,name),Path.Combine(root,"state")));
            ShowList(null,false);HighlightPath(album.Folder);
            Check(album.Order.Count==count && visible.Count!=0,name+" entries");
            Files.UpdateLayout();
            if(count>0)await Wait(()=>Preview.Source!=null && Pictures.Dimensions(album.PathOf(Current!.Name),Current)!="","preview "+name);
            var first=watch.ElapsedMilliseconds;
            await Capture(name);
            var panel=Descendant<WpfToolkit.Controls.VirtualizingWrapPanel>(Files)!;
            var realized=VisualTreeHelper.GetChildrenCount(panel);
            Report($"{name} first preview {first} ms, realized {realized}/{visible.Count}, working set {Environment.WorkingSet/1048576} MiB");
            Check(realized>0 && realized<80,"virtualization");
            if(count==0){Check(visible.Any(p=>p.Directory) && visible.Any(p=>!p.Directory),"document list");continue;}
            if(count==2){
                Check(visible[0].Directory && visible.Any(p=>!p.Picture && !p.Directory),"mixed slots");
                var original=sorted[0];
                await Reorder(2);Check(sorted[1]==original && album.Custom,"custom");
                await Capture("custom");
                var dialog=RenameDialog(album,out _);dialog.Show();await Capture("rename",(FrameworkElement)dialog.Content);dialog.Close();
                album.Dispose();album=new Album(Path.Combine(root,name),Path.Combine(root,"state"));
                Check(album.Custom && album.Order[1]==original,"restore");
                mode=standard;
            }
            if(count==100){
                View(this,new());await Wait(()=>Large.Source is BitmapSource b && b.PixelWidth>800,"viewer");
                await Capture("viewer");Navigate(1);await Wait(()=>Large.Source is BitmapSource b && b.PixelWidth>800,"next");
                Back();Display();
            }
            if(count==5000){
                int Columns(){
                    Files.UpdateLayout();
                    var p=(ListBoxItem)Files.ItemContainerGenerator.ContainerFromIndex(0);
                    var q=(ListBoxItem)Files.ItemContainerGenerator.ContainerFromIndex(1);
                    Check(p!=null && q!=null && p.TranslatePoint(new(),Files).Y==q.TranslatePoint(new(),Files).Y,"not horizontal");
                    return (int)(Scroller.ViewportWidth/ThumbSize.Value);
                }
                int wide=Columns();Width=920;ThumbSize.Value=204;await Task.Delay(400);
                Check(Columns()<wide,"resize");
                var last=visible[^1];Files.SelectedItem=last;Files.ScrollIntoView(last);
                await Wait(()=>Files.ItemContainerGenerator.ContainerFromItem(last) is ListBoxItem tile && Descendant<Image>(tile)?.Source!=null,"last thumb");
                await Capture("last");
                Check(VisualTreeHelper.GetChildrenCount(panel)<80,"end virtualization");
            }
            Preview.Source=null;
        }
        Report("PASS");
    }
}
