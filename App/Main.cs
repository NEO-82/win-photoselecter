using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.VisualBasic;

namespace JS;

public partial class MainWindow:Window
{
    [STAThread]
    static int Main(string[] args)
    {
        var app=new Application();
        var window=new MainWindow();
        if(args.Contains("--smoke"))
        {
            window.ContentRendered+=async (_,_)=>{
                try
                {
                    await window.Smoke();
                    window.Close();
                }
                catch(Exception error)
                {
                    File.WriteAllText(Path.Combine(Path.GetTempPath(),"js-smoke-"+Environment.ProcessId+".log"),error.ToString());
                    app.Shutdown(1);
                }
            };
        }
        return app.Run(window);
    }

    async Task Smoke()
    {
        var root=Directory.CreateTempSubdirectory();
        try
        {
            var pixels=BitmapSource.Create(64,32,96,96,PixelFormats.Bgr24,null,new byte[64*32*3],64*3);
            foreach(var ext in new[]{"jpg","png"})
            {
                BitmapEncoder encoder=ext=="jpg"?new JpegBitmapEncoder():new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(pixels));
                using var output=File.Create(Path.Combine(root.FullName,"사진."+ext));
                encoder.Save(output);
            }
            album=new Album(root.FullName,root.FullName);
            ShowList();
            if(Files.Items.Count!=2)throw new InvalidDataException("Missing images");
            foreach(var p in visible)
            {
                Files.SelectedItem=p;
                View(this,new RoutedEventArgs());
                for(int n=0;n<100 && Large.Source==null;n++)await Task.Delay(50);
                if(Large.Source is not BitmapSource {PixelWidth:64,PixelHeight:32})throw new InvalidDataException(p.Name);
                Back();
            }
        }
        finally
        {
            selection.Cancel();
            thumbs.Cancel();
            album?.Dispose();
            album=null;
            for(int i=0;i<20;i++)
            {
                try { root.Delete(true);break; }
                catch(IOException) when(i<19){await Task.Delay(100);}
            }
        }
    }

    Album? album;
    List<Photo> sorted=[], visible=[];
    Dictionary<string,DateTime?> dates=[];
    string mode="파일 이름순";
    bool reverse, busy;
    int zoom=100;
    Point start;
    string[]? previous;
    CancellationTokenSource selection=new(), thumbs=new();
    bool Viewing=>Viewer.IsVisible;
    Photo? Current=>Files.SelectedItem as Photo;
    public MainWindow()
    {
        InitializeComponent();
        foreach(var drive in Directory.GetLogicalDrives()) Tree.Items.Add(Node(drive));
        Closing+=(_,e)=>{e.Cancel=busy; if(!busy) album?.Dispose();};
    }
    TreeViewItem Node(string path)
    {
        var item=new TreeViewItem{Header=new DirectoryInfo(path).Name,Tag=path};
        item.Items.Add("…");
        item.Expanded+=async(_,e)=>{
            e.Handled=true;
            if(item.Items.Count!=1 || item.Items[0] is not string) return;
            item.Items.Clear();
            try {
                foreach(var dir in await Task.Run(()=>Directory.GetDirectories(path).Order().ToArray())) item.Items.Add(Node(dir));
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        };
        return item;
    }
    async Task Run(Func<Task> action)
    {
        if(busy)return;
        busy=true;
        Browser.IsEnabled=false;
        Status.Text="처리 중…";
        try { await action(); }
        catch(Exception ex){ MessageBox.Show(this,ex.Message,"J♡S"); }
        finally { Browser.IsEnabled=true; busy=false; Count(); }
    }
    void Choose(object s,RoutedEventArgs e)
    {
        var dlg=new OpenFolderDialog();
        if(dlg.ShowDialog(this)==true) Open(dlg.FolderName);
    }
    void ExitApp(object s,RoutedEventArgs e)=>Close();
    void FolderSelected(object s,RoutedPropertyChangedEventArgs<object> e)
    {
        if(e.NewValue is TreeViewItem node) Open((string)node.Tag);
    }
    void Reload(object s,RoutedEventArgs e){if(album!=null)Open(album.Folder);}
    async void Open(string path)=>await Run(async()=>{
        thumbs.Cancel(); thumbs=new();
        selection.Cancel();
        Files.ItemsSource=null;
        album?.Dispose(); album=null;
        visible=[]; sorted=[]; previous=null; dates.Clear();
        Back();
        album=await Task.Run(()=>new Album(path));
        await Recover();
        mode="파일 이름순"; reverse=false;
        ShowList();
    });
    async Task Recover()
    {
        if(album?.Pending!=true)return;
        if(MessageBox.Show(this,"중단된 이름 변경을 복구하시겠습니까? 다른 프로그램의 파일 작업을 먼저 종료하세요.","J♡S",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes)
            await Task.Run(()=>album.Recover());
    }
    void Count()=>Status.Text=album?.Pending==true?"복구 필요 · 원래 장치를 연결하고 Ctrl+R":$"{mode} {(reverse?"↓":"↑")}  ·  {visible.Count}장  ·  선택 {Files.SelectedItems.Count}장    {album?.Folder}";
    void ShowList(string? focus=null)
    {
        if(album==null || album.Pending)return;
        focus??=Current?.Name;
        var chosen=Files.SelectedItems.Cast<Photo>().Select(p=>p.Name).ToHashSet();
        var all=album.Order;
        var names=all.OrderBy(p=>p.Name,StringComparer.OrdinalIgnoreCase);
        sorted=mode switch {
            "사용자 지정"=>all.ToList(),
            "크기순"=>names.OrderBy(p=>reverse?-p.Bytes:p.Bytes).ToList(),
            "촬영 시간순"=>names.OrderBy(p=>dates.GetValueOrDefault(p.Name) is {} date?(reverse?-date.Ticks:date.Ticks):long.MaxValue).ToList(),
            _=>reverse?names.Reverse().ToList():names.ToList()
        };
        visible=sorted.Where(p=>(HiddenFiles.IsChecked || !p.Hidden) && (Tagged.IsChecked!=true || p.Tagged)).ToList();
        Files.ItemsSource=visible;
        Files.SelectedItem=visible.FirstOrDefault(p=>p.Name==focus);
        foreach(var p in visible.Where(p=>chosen.Contains(p.Name) && p!=Current)) Files.SelectedItems.Add(p);
        if(Current!=null) Files.ScrollIntoView(Current);
        else Back();
        Count();
    }
    async void Sort(object sender,RoutedEventArgs e)
    {
        if(album==null || album.Pending)return;
        var next=(string)((Button)sender).Content;
        await Run(async()=>{
            if(next=="촬영 시간순" && dates.Count==0)
                dates=await Task.Run(()=>album.Order.ToDictionary(p=>p.Name,p=>Pictures.Capture(album.PathOf(p.Name))));
            reverse=next!="사용자 지정" && next==mode && !reverse;
            mode=next; ShowList();
        });
    }
    void Filter(object s,RoutedEventArgs e)=>ShowList();
    async void ToggleTag(object s,RoutedEventArgs e)
    {
        if(Current is not {} p || album==null)return;
        var index=Files.SelectedIndex;
        await Run(async()=>{
            await Task.Run(()=>album.Save(album.Order.Select(x=>x==p?p with {Tagged=!p.Tagged}:x)));
            ShowList(Tagged.IsChecked==true?visible.ElementAtOrDefault(index+1)?.Name??visible.ElementAtOrDefault(index-1)?.Name:p.Name);
        });
    }
    void Begin(object s,MouseButtonEventArgs e)
    {
        start=e.GetPosition(Files);
        if(Keyboard.Modifiers==ModifierKeys.None && Files.SelectedItems.Count>1 &&
            ItemsControl.ContainerFromElement(Files,(DependencyObject)e.OriginalSource) is ListBoxItem {IsSelected:true}) e.Handled=true;
    }
    void Drag(object s,MouseEventArgs e)
    {
        if(e.LeftButton==MouseButtonState.Pressed && Files.SelectedItems.Count>0 && (start-e.GetPosition(Files)).Length>6)
            DragDrop.DoDragDrop(Files,new DataObject(typeof(ListBox),Files),DragDropEffects.Move);
    }
    void Over(object s,DragEventArgs e)
    {
        e.Effects=e.Data.GetDataPresent(typeof(ListBox))?DragDropEffects.Move:DragDropEffects.None;
        if(ItemsControl.ContainerFromElement(Files,(DependencyObject)e.OriginalSource) is ListBoxItem item)
        {
            int i=visible.IndexOf((Photo)item.Content);
            var y=e.GetPosition(Files).Y;
            if(y<24 && i>0) Files.ScrollIntoView(visible[i-1]);
            if(y>Files.ActualHeight-24 && i+1<visible.Count) Files.ScrollIntoView(visible[i+1]);
        }
    }
    async void DropPhotos(object s,DragEventArgs e)
    {
        if(album==null || e.Data.GetData(typeof(ListBox))!=Files)return;
        int boundary=sorted.Count;
        if(ItemsControl.ContainerFromElement(Files,(DependencyObject)e.OriginalSource) is ListBoxItem item)
            boundary=sorted.IndexOf((Photo)item.Content)+(e.GetPosition(item).Y>item.ActualHeight/2?1:0);
        var next=Album.Move(sorted,Files.SelectedItems.Cast<Photo>().Select(p=>p.Name).ToHashSet(),boundary);
        if(next.SequenceEqual(sorted))return;
        await Run(async()=>{
            previous=sorted.Select(p=>p.Name).ToArray();
            await Task.Run(()=>album.Save(next));
            mode="사용자 지정"; reverse=false; ShowList();
        });
    }
    async void Undo(object s,RoutedEventArgs e)
    {
        if(album==null || previous==null)return;
        await Run(async()=>{
            var map=album.Order.ToDictionary(p=>p.Name);
            await Task.Run(()=>album.Save(previous.Select(n=>map[n])));
            previous=null; mode="사용자 지정"; ShowList();
        });
    }

    async void Rename(object s,RoutedEventArgs e)
    {
        if(album==null || album.Pending || sorted.Count==0)return;
        var selected=Files.SelectedItems.Cast<Photo>().ToHashSet();
        if(selected.Count>0)
        {
            var scope=MessageBox.Show(this,$"선택한 {selected.Count}장만 변경할까요?\n아니요를 선택하면 숨김·필터 제외 사진까지 전체 {sorted.Count}장을 변경합니다.","J♡S",MessageBoxButton.YesNoCancel);
            if(scope==MessageBoxResult.Cancel)return;
            if(scope==MessageBoxResult.No)selected.Clear();
        }
        var settings=Interaction.InputBox("접두어 | 시작 번호 | 자릿수 | 접미어","일괄 이름 변경","KJG|1|4|");
        if(settings=="")return;
        await Run(async()=>{
            var a=settings.Split('|');
            if(a.Length!=4)throw new IOException("구분자 | 를 확인하세요.");
            var plan=await Task.Run(()=>album.Preview(sorted.Where(p=>selected.Count==0 || selected.Contains(p)),a[0],long.Parse(a[1]),int.Parse(a[2]),a[3]));
            var panel=new DockPanel();
            var dialog=new Window{Title=$"{mode} · {plan.Length}장 미리보기",Width=570,Height=500,Content=panel,Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var apply=new Button{Content="다른 파일 작업 종료 후 이름 변경",Height=40};
            apply.Click+=(_,_)=>dialog.DialogResult=true;
            DockPanel.SetDock(apply,Dock.Bottom);
            panel.Children.Add(apply);
            panel.Children.Add(new ListBox{ItemsSource=plan.Select(r=>r.Photo.Name+"   →   "+r.Target).ToArray()});
            if(dialog.ShowDialog()!=true)return;
            previous=null;
            try {await Task.Run(()=>album.Rename(plan));}
            catch(Exception ex) {MessageBox.Show(this,ex.Message,"J♡S");await Recover();}
            if(album.Pending){Files.ItemsSource=null;return;}
            dates.Clear();
            if(mode=="촬영 시간순") dates=await Task.Run(()=>album.Order.ToDictionary(p=>p.Name,p=>Pictures.Capture(album.PathOf(p.Name))));
            ShowList();
        });
    }
    void Thumb(object s,RoutedEventArgs e)=>LoadThumb((Image)s);
    void Thumb(object s,DependencyPropertyChangedEventArgs e)=>LoadThumb((Image)s);
    async void LoadThumb(Image image)
    {
        image.Source=null;
        if(album==null || image.DataContext is not Photo p)return;
        var token=thumbs.Token;
        var bitmap=await Pictures.Load(album.PathOf(p.Name),p,200,token);
        if(!token.IsCancellationRequested && ReferenceEquals(image.DataContext,p))image.Source=bitmap;
    }
    void Selected(object s,SelectionChangedEventArgs e){Count();Display();}
    async void Display()
    {
        selection.Cancel();selection=new();
        var token=selection.Token;
        if(album==null || Current is not {} p){Preview.Source=null;Caption.Text="";return;}
        Caption.Text=Info.Text=(p.Tagged?"🟥 ":"")+p.Name;
        var width=Viewing?0:640;
        var bitmap=await Pictures.Load(album.PathOf(p.Name),p,width,token);
        if(token.IsCancellationRequested)return;
        if(bitmap==null)Caption.Text=Info.Text=p.Name+" · 미리보기 불가";
        if(Viewing){Large.Source=bitmap;Scale();}
        else Preview.Source=bitmap;
        foreach(int i in new[]{Files.SelectedIndex+1,Files.SelectedIndex-1})
            if(i>=0 && i<visible.Count) _=Pictures.Load(album.PathOf(visible[i].Name),visible[i],width,token);
    }
    void View(object s,RoutedEventArgs e)
    {
        if(Current==null)return;
        Viewer.Visibility=Visibility.Visible;Display();
    }
    void Back(){Viewer.Visibility=Visibility.Collapsed;Large.Source=null;Viewer.ReleaseMouseCapture();}
    void Down(object s,MouseButtonEventArgs e)
    {
        if(e.ClickCount==2){Back();Display();return;}
        Viewer.CaptureMouse();Scale();
    }
    void Pan(object s,MouseEventArgs e){if(Viewer.IsMouseCaptured)Scale();}
    void Up(object s,RoutedEventArgs e){Viewer.ReleaseMouseCapture();Scale();}
    void Scale()
    {
        Large.RenderTransform=Transform.Identity;
        if(!Viewer.IsMouseCaptured || Large.Source is not System.Windows.Media.Imaging.BitmapSource b || Large.ActualWidth<=0)return;
        var dpi=VisualTreeHelper.GetDpi(Large);
        var pt=Mouse.GetPosition(Large);
        Large.RenderTransform=new ScaleTransform(b.PixelWidth*zoom/100/dpi.DpiScaleX/Large.ActualWidth,b.PixelHeight*zoom/100/dpi.DpiScaleY/Large.ActualHeight,pt.X,pt.Y);
    }
    void Keys(object s,KeyEventArgs e)
    {
        if(busy)return;
        e.Handled=true;
        if(Keyboard.Modifiers==ModifierKeys.Control)
        {
            if(e.Key==Key.A)Files.SelectAll();
            else if(e.Key==Key.O)Choose(s,e);
            else if(e.Key==Key.R)Reload(s,e);
            else if(e.Key==Key.Z)Undo(s,e);
            else if(e.Key==Key.Up && album!=null && Directory.GetParent(album.Folder) is {} parent)Open(parent.FullName);
            else e.Handled=false;
            return;
        }
        switch(e.Key)
        {
            case Key.Enter: View(s,e);break;
            case Key.Escape:if(Viewing){Back();Display();}else Files.UnselectAll();break;
            case Key.OemPipe:case Key.OemBackslash:if(!e.IsRepeat)ToggleTag(s,e);break;
            case Key.Right:case Key.Left:
                if(visible.Count>0){Files.SelectedIndex=Math.Clamp(Files.SelectedIndex+(e.Key==Key.Right?1:-1),0,visible.Count-1);Files.ScrollIntoView(Current);}
                break;
            case Key.Add:case Key.OemPlus:zoom=Math.Min(200,zoom+10);Scale();break;
            case Key.Subtract:case Key.OemMinus:zoom=Math.Max(100,zoom-10);Scale();break;
            default:e.Handled=false;break;
        }
    }
}
