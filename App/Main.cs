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
        if(args.Contains("--gallery") && (args.Length!=2 || Environment.GetEnvironmentVariable("GITHUB_ACTIONS")!="true"))return 2;
        if(args.Contains("--smoke") || args.Contains("--gallery"))
        {
            var log=Path.Combine(Path.GetTempPath(),"js-smoke-"+Environment.ProcessId+".log");
            AppDomain.CurrentDomain.UnhandledException+=(_,e)=>File.AppendAllText(log,e.ExceptionObject.ToString());
            app.DispatcherUnhandledException+=(_,e)=>{
                File.AppendAllText(log,e.Exception.ToString());
                e.Handled=true;app.Shutdown(1);
            };
        }
        var window=new MainWindow();
        if(args.Contains("--smoke") || args.Contains("--gallery"))
        {
            window.ContentRendered+=async (_,_)=>{
                try
                {
                    if(args.Contains("--gallery")) await window.Gallery(args[1]); else await window.Smoke();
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
            album=new Album(root.FullName,Path.Combine(root.FullName,".state"));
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
        Setup();
        Count();
        Closing+=(_,e)=>{e.Cancel=busy; if(!busy){SaveSettings();album?.Dispose();}};
    }
    const string CustomName="사용자 정의 정렬";
    string standard="파일 이름순";
    bool descending, refreshing;
    (string mode,bool reverse,bool custom) undo;
    static readonly StringComparer Natural=StringComparer.Create(System.Globalization.CultureInfo.CurrentCulture,
        System.Globalization.CompareOptions.NumericOrdering | System.Globalization.CompareOptions.IgnoreCase);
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
    void Reload(object s,RoutedEventArgs e){if(album!=null)Open(album.Folder);}
    async void Open(string path)=>await Run(async()=>{
        var same=album?.Folder==path;
        var focus=same?Current?.Name:null;
        thumbs.Cancel(); thumbs=new();selection.Cancel();
        Files.ItemsSource=null;
        album?.Dispose(); album=null;
        visible=[];sorted=[];previous=null;dates.Clear();
        Back();
        album=await Task.Run(()=>new Album(path));
        await Recover();
        if(!same){
            mode=album.Custom?CustomName:standard;
            reverse=mode!=CustomName && descending;
            Tagged.IsChecked=false;
        }
        if(mode=="촬영 시간순")await ReadDates();
        ShowList(focus);
        HighlightPath(album.Folder);
    });
    async Task Recover()
    {
        if(album?.Pending!=true)return;
        if(MessageBox.Show(this,"중단된 이름 변경을 복구하시겠습니까? 다른 프로그램의 파일 작업을 먼저 종료하세요.","J♡S",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes)
            await Task.Run(()=>album.Recover());
    }
    void Count()
    {
        ShowButton.IsEnabled=Current?.Picture==true;
        TagButton.IsEnabled=ShowButton.IsEnabled && album?.ReadOnly==false;
        TrashButton.IsEnabled=TagButton.IsEnabled;
        ResetOrder.Visibility=album?.Custom==true?Visibility.Visible:Visibility.Collapsed;
        foreach(var b in new[]{ByName,ByDate,BySize,Custom})
        {
            b.Tag??=b.Content;
            bool active=(string)b.Tag==mode;
            b.Content=b.Tag+(active && b!=Custom?(reverse?" ↓":" ↑"):"");
            b.SetResourceReference(ForegroundProperty,active?"Rose":"Ink");
        }
        var summary=album==null?"폴더를 선택하세요":$"{album.Folder}   —   {visible.Count}개 항목 · 선택 {Files.SelectedItems.Count}개 · {mode}"+(album.ReadOnly?" · 읽기 전용":"");
        Status.Text=album?.Pending==true?"복구 필요 · 원래 장치를 연결하고 Ctrl+R":summary;
    }
    void ShowList(string? focus=null,bool preserve=true)
    {
        if(album==null || album.Pending)return;
        if(preserve)focus??=Current?.Name;
        var chosen=preserve?Files.SelectedItems.Cast<Photo>().Select(p=>p.Name).ToHashSet():[];
        var names=album.Order.OrderBy(p=>p.Name,Natural);
        sorted=mode switch {
            CustomName=>album.Order.ToList(),
            "크기순"=>names.OrderBy(p=>reverse?-p.Bytes:p.Bytes).ToList(),
            "촬영 시간순"=>names.OrderBy(p=>dates.GetValueOrDefault(p.Name) is {} date?(reverse?-date.Ticks:date.Ticks):long.MaxValue).ToList(),
            _=>reverse?names.Reverse().ToList():names.ToList()
        };
        bool Shown(Photo p)=>HiddenFiles.IsChecked || !p.Hidden;
        var photos=sorted.Where(Shown).ToList();
        int slot=0;
        visible=Tagged.IsChecked==true?photos.Where(p=>p.Tagged).ToList():
            album.Other.Where(Shown).Concat(photos).OrderByDescending(p=>p.Directory).ThenBy(p=>p.Name,Natural)
            .Select(p=>p.Picture?photos[slot++]:p).ToList();
        refreshing=true;
        Files.ItemsSource=visible;
        Files.SelectedItem=visible.FirstOrDefault(p=>p.Name==focus)??visible.FirstOrDefault(p=>p.Picture);
        foreach(var p in visible.Where(p=>chosen.Contains(p.Name) && p!=Current)) Files.SelectedItems.Add(p);
        refreshing=false;
        if(Current!=null)Files.ScrollIntoView(Current);
        if(Current?.Picture!=true)Back();
        Count();Display();
    }
    async Task ReadDates()
    {
        if(album!=null)dates=await Task.Run(()=>album.Order.ToDictionary(p=>p.Name,p=>Pictures.Capture(album.PathOf(p.Name))));
    }
    async void Sort(object sender,RoutedEventArgs e)
    {
        if(album==null || album.Pending)return;
        var next=(string)((Button)sender).Tag;
        await Run(async()=>{
            if(next=="촬영 시간순" && dates.Count==0)await ReadDates();
            if(next==CustomName)
            {
                if(!album.Custom)await SaveOrder(sorted,true);
                reverse=false;
            }
            else
            {
                reverse=next==mode?!reverse:mode==CustomName && next==standard && descending;
                standard=next; descending=reverse;
            }
            mode=next; ShowList();
        });
    }
    async Task SaveOrder(List<Photo> order,bool custom)
    {
        if(album==null)return;
        var old=album.Order;
        var before=(mode,reverse,album.Custom);
        await Task.Run(()=>album.Save(order,custom));
        undo=before;previous=old.Select(p=>p.Name).ToArray();
    }
    async void Reset(object s,RoutedEventArgs e)
    {
        if(album==null || MessageBox.Show(this,"저장된 순서를 초기화할까요?","J♡S",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        await Run(async()=>{await SaveOrder(album.Order.OrderBy(p=>p.Name,Natural).ToList(),false);mode=standard;reverse=descending;ShowList();});
    }
    async void Undo(object s,RoutedEventArgs e)
    {
        if(album==null || previous==null)return;
        await Run(async()=>{
            var map=album.Order.ToDictionary(p=>p.Name);
            await Task.Run(()=>album.Save(previous.Select(n=>map[n]),undo.custom));
            previous=null;mode=undo.mode;reverse=undo.reverse; ShowList();
        });
    }
    void Filter(object s,RoutedEventArgs e){if(s==HiddenFiles)RefreshTree();ShowList();}
    async void ToggleTag(object s,RoutedEventArgs e)
    {
        if(Current is not {Picture:true} p || album==null)return;
        var index=Files.SelectedIndex;
        await Run(async()=>{
            await Task.Run(()=>album.Save(album.Order.Select(x=>x==p?p with {Tagged=!p.Tagged}:x)));
            ShowList(Tagged.IsChecked==true?visible.ElementAtOrDefault(index+1)?.Name??visible.ElementAtOrDefault(index-1)?.Name:p.Name);
        });
    }
    void Thumb(object s,RoutedEventArgs e)=>LoadThumb((Image)s);
    void Thumb(object s,DependencyPropertyChangedEventArgs e){if(((Image)s).IsLoaded)LoadThumb((Image)s);}
    void UnloadThumb(object s,RoutedEventArgs e)
    {
        var image=(Image)s;
        if(image.Tag is CancellationTokenSource pending){pending.Cancel();pending.Dispose();image.Tag=null;}
        image.Source=null;
    }
    async void LoadThumb(Image image)
    {
        UnloadThumb(image,new());
        if(album==null || image.DataContext is not Photo p)return;
        var cts=CancellationTokenSource.CreateLinkedTokenSource(thumbs.Token);
        image.Tag=cts;
        var token=cts.Token;
        image.MaxWidth=p.Picture?double.PositiveInfinity:56;
        var path=album.PathOf(p.Name);
        var width=(int)Math.Clamp(ThumbSize.Value*VisualTreeHelper.GetDpi(this).DpiScaleX,256,640);
        var bitmap=p.Picture?await Pictures.Load(path,p,width,token):await ShellIcon.Get(path,p.Directory);
        if(!token.IsCancellationRequested && ReferenceEquals(image.DataContext,p))image.Source=bitmap;
    }
    void Selected(object s,SelectionChangedEventArgs e){if(!refreshing){Count();Display();}}
    async void Display()
    {
        selection.Cancel();selection=new();
        var token=selection.Token;
        if(album==null || Current is not {} p){Preview.Source=null;Caption.Text="";return;}
        var path=album.PathOf(p.Name);
        Caption.Text=Info.Text=(p.Tagged?"🟥 ":"")+p.Name;
        var width=Viewing?0:Math.Max(640,(int)(Preview.ActualWidth*VisualTreeHelper.GetDpi(this).DpiScaleX));
        var bitmap=p.Picture?await Pictures.Load(path,p,width,token):await ShellIcon.Get(path,p.Directory);
        if(token.IsCancellationRequested)return;
        Preview.MaxWidth=p.Picture?double.PositiveInfinity:96;
        if(bitmap==null)Caption.Text=Info.Text=p.Name+" · 미리보기 불가";
        else if(p.Picture)Caption.Text+="\n"+Pictures.Dimensions(path,p)+" · "+Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        if(Viewing){Large.Source=bitmap;Scale();}
        else Preview.Source=bitmap;
        if(!p.Picture)return;
        foreach(int delta in new[]{1,-1})
            if(Neighbor(delta) is {} n)_=Pictures.Load(album.PathOf(n.Name),n,width,token);
    }
    Photo? Neighbor(int delta)
    {
        for(int i=Files.SelectedIndex+delta;i>=0 && i<visible.Count;i+=delta)if(visible[i].Picture)return visible[i];
        return null;
    }
    void Navigate(int delta)
    {
        if(Neighbor(delta) is {} p){Files.SelectedItem=p;Files.ScrollIntoView(p);}
    }
    void Prev(object s,RoutedEventArgs e)=>Navigate(-1);
    void Next(object s,RoutedEventArgs e)=>Navigate(1);
    void View(object s,RoutedEventArgs e)
    {
        if(e is MouseButtonEventArgs mouse)
        {
            if(Hit(mouse.OriginalSource) is not {} hit || mouse.ChangedButton!=MouseButton.Left)return;
            Files.SelectedItem=hit.Content;
            e.Handled=true;
        }
        if(Current is not {} p || album==null)return;
        var path=album.PathOf(p.Name);
        if(p.Directory){Open(path);return;}
        if(!p.Picture)
        {
            try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path){UseShellExecute=true});}
            catch(Exception error){MessageBox.Show(this,error.Message);}
            return;
        }
        Viewer.Visibility=Visibility.Visible;
        Large.Source=Preview.Source;Display();
    }
    void Back(){Viewer.Visibility=Visibility.Collapsed;Large.Source=null;Viewer.ReleaseMouseCapture();}
    readonly System.Windows.Threading.DispatcherTimer hold=new();
    bool magnify;
    Point press;
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern uint GetDoubleClickTime();
    void Down(object s,MouseButtonEventArgs e)
    {
        if(e.ClickCount==2){Back();Display();return;}
        press=e.GetPosition(Viewer);
        Viewer.CaptureMouse();hold.Interval=TimeSpan.FromMilliseconds(GetDoubleClickTime());hold.Start();
    }
    void Pan(object s,MouseEventArgs e){if(Viewer.IsMouseCaptured && (magnify || (e.GetPosition(Viewer)-press).Length>3))Magnify();}
    void Magnify(){hold.Stop();magnify=Viewer.IsMouseCaptured;Scale();}
    void Up(object s,RoutedEventArgs e){hold.Stop();magnify=false;Viewer.ReleaseMouseCapture();Scale();}
    void Scale()
    {
        Large.RenderTransform=Transform.Identity;
        if(!magnify || Large.Source is not BitmapSource b || Viewer.ActualWidth<=0)return;
        var dpi=VisualTreeHelper.GetDpi(Large);
        var pt=Mouse.GetPosition(Viewer);
        double w=Viewer.ActualWidth,h=Viewer.ActualHeight,fit=Math.Min(w/b.PixelWidth,h/b.PixelHeight);
        double k=zoom/100d/dpi.DpiScaleX;
        double Offset(double cursor,double pixels,double viewport)
        {
            var fraction=Math.Clamp((cursor-(viewport-pixels*fit)/2)/(pixels*fit),0,1);
            return pixels*k<=viewport?(viewport-pixels*k)/2:Math.Clamp(cursor-fraction*pixels*k,viewport-pixels*k,0);
        }
        Large.RenderTransform=new MatrixTransform(k/fit,0,0,k/fit,Offset(pt.X,b.PixelWidth,w),Offset(pt.Y,b.PixelHeight,h));
    }
    void Keys(object s,KeyEventArgs e)
    {
        if(busy){if(e.Key==Key.Escape)copyCancel?.Cancel();return;}
        e.Handled=true;
        if(Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift) && e.Key==Key.OemPeriod)
        {HiddenFiles.IsChecked=!HiddenFiles.IsChecked;Filter(HiddenFiles,e);return;}
        if(Keyboard.Modifiers==ModifierKeys.Control)
        {
            if(e.Key==Key.A && !Viewing)Files.SelectAll();
            else if(e.Key==Key.O)Choose(s,e);
            else if(e.Key==Key.R)Reload(s,e);
            else if(e.Key==Key.Z)Undo(s,e);
            else if(e.Key==Key.C)Copy(s,e);
            else if(e.Key==Key.V)Paste(s,e);
            else if(e.Key==Key.W)Close();
            else if(e.Key==Key.Up)ParentFolder(s,e);
            else e.Handled=false;
            return;
        }
        if(Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)){e.Handled=false;return;}
        switch(e.Key)
        {
            case Key.Enter: if(!Viewing)View(s,e);break;
            case Key.Escape:if(Viewing){Back();Display();}else Files.UnselectAll();break;
            case Key.Delete:case Key.Back:if(!e.IsRepeat)Trash(s,e);break;
            case Key.OemPipe:case Key.OemBackslash:if(!e.IsRepeat)ToggleTag(s,e);break;
            case Key.Right:case Key.Left:
                if(Viewing)Navigate(e.Key==Key.Right?1:-1);
                else e.Handled=false;
                break;
            case Key.Add:case Key.OemPlus:SetZoom(Math.Min(200,zoom+10));break;
            case Key.Subtract:case Key.OemMinus:SetZoom(Math.Max(100,zoom-10));break;
            default:e.Handled=false;break;
        }
    }
}
