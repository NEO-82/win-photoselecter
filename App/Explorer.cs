using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace JS;

static class ShellIcon
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Info
    {
        public IntPtr icon;
        public int index;
        public uint flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)]public string name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)]public string type;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string name,uint attributes,out Info info,uint length,uint flags);
    [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr icon);
    static readonly Dictionary<string,Task<BitmapSource?>> icons=new(StringComparer.OrdinalIgnoreCase);
    public static Task<BitmapSource?> Get(string path,bool directory)
    {
        string key=directory?"folder":Path.GetExtension(path);
        if(icons.TryGetValue(key,out var cached))return cached;
        if(icons.Count>400)icons.Clear();
        return icons[key]=Task.Run<BitmapSource?>(()=>{
            if(SHGetFileInfo("item"+(directory?"":key),directory?16u:128u,out var info,(uint)Marshal.SizeOf<Info>(),0x110)==IntPtr.Zero)return null;
            try{
                var result=Imaging.CreateBitmapSourceFromHIcon(info.icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                result.Freeze();return result;
            }finally{DestroyIcon(info.icon);}
        });
    }
}

public partial class MainWindow
{
    record Settings(string Theme,double Size,double Left,double Right,double Width,double Height,bool Hidden,string Folder,string Sort,bool Descending);
    readonly string settingsPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"JSPhotoSelect","window.json");
    readonly bool testing=Environment.GetCommandLineArgs().Any(a=>a is "--smoke" or "--gallery");
    string theme="다크";
    readonly DispatcherTimer media=new(){Interval=TimeSpan.FromSeconds(3)};
    string drives="";
    void Setup()
    {
        hold.Tick+=(_,_)=>Magnify();
        foreach(var name in new[]{"시스템","다크","라이트"}){
            var item=new MenuItem{Header=name};
            item.Click+=(_,_)=>ApplyTheme(name);
            Themes.Items.Add(item);
        }
        for(int n=100;n<=200;n+=10){
            var item=new MenuItem{Header=n+"%",Tag=n};
            item.Click+=(_,_)=>SetZoom((int)item.Tag);
            Zooms.Items.Add(item);
        }
        SetZoom(100);
        if(!testing && File.Exists(settingsPath))try{
            if(JsonSerializer.Deserialize<Settings>(File.ReadAllText(settingsPath)) is {} saved){
                theme=saved.Theme;
                ThumbSize.Value=saved.Size;
                Width=Math.Clamp(saved.Width,MinWidth,Math.Max(MinWidth,SystemParameters.WorkArea.Width));
                Height=Math.Clamp(saved.Height,MinHeight,Math.Max(MinHeight,SystemParameters.WorkArea.Height));
                LeftPane.Width=new GridLength(Math.Clamp(saved.Left,10,42),GridUnitType.Star);
                RightPane.Width=new GridLength(Math.Clamp(saved.Right,10,42),GridUnitType.Star);
                HiddenFiles.IsChecked=saved.Hidden;
                standard=mode=saved.Sort;descending=reverse=saved.Descending;
                Loaded+=async(_,_)=>{if(await Task.Run(()=>Directory.Exists(saved.Folder)) && album==null && IsVisible)Open(saved.Folder);};
            }
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or ArgumentException){}
        ApplyTheme(theme);
        RefreshTree();
        media.Tick+=(_,_)=>{
            if(!busy && drives!=string.Join('|',Directory.GetLogicalDrives()))RefreshTree();
        };
        media.Start();
        Closed+=(_,_)=>media.Stop();
        ThumbSize.ValueChanged+=(_,_)=>{
            if(Descendant<WpfToolkit.Controls.VirtualizingWrapPanel>(Files) is {} panel)
                panel.ItemSize=new Size(ThumbSize.Value,ThumbSize.Value);
        };
    }
    void SaveSettings()
    {
        if(testing)return;
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
            var temp=settingsPath+Guid.NewGuid();
            var middle=Math.Max(1,Surface.ActualWidth);
            File.WriteAllText(temp,JsonSerializer.Serialize(new Settings(theme,ThumbSize.Value,60*LeftPane.ActualWidth/middle,60*RightPane.ActualWidth/middle,
                RestoreBounds.Width,RestoreBounds.Height,HiddenFiles.IsChecked,album?.Folder??"",standard,descending)));
            File.Move(temp,settingsPath,true);
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException){}
    }
    void ApplyTheme(string name)
    {
        theme=name;
        bool dark=name=="다크" || (name=="시스템" && (int?)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1)==0);
        foreach(MenuItem item in Themes.Items)item.IsChecked=(string)item.Header==name;
        void Set(string key,string night,string day)=>Resources[key]=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#"+(dark?night:day)));
        Set("Base","202329","F4F3F4");Set("PanelFill","2D3037","ECEBED");Set("CanvasFill","292C32","FAF9FA");
        Set("SelectionFill","614650","E9D3DA");Set("Rose","D4A0AC","95586B");Set("Ink","F3F3F4","252831");
        Set("Muted","B9BBC3","666974");Set("ButtonFill","40434A","FFFFFF");
        Resources[SystemColors.HighlightBrushKey]=Resources[SystemColors.InactiveSelectionHighlightBrushKey]=Resources["SelectionFill"];
        Resources[SystemColors.HighlightTextBrushKey]=Resources[SystemColors.InactiveSelectionHighlightTextBrushKey]=Resources["Ink"];
    }
    void SetZoom(int value)
    {
        zoom=value;
        foreach(MenuItem item in Zooms.Items)item.IsChecked=(int)item.Tag==value;
        Scale();
    }
    void Minimize(object s,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void Maximize(object s,RoutedEventArgs e)=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
    void ParentFolder(object s,RoutedEventArgs e){if(album!=null && Directory.GetParent(album.Folder) is {} parent)Open(parent.FullName);}
    void RefreshTree()
    {
        var roots=Directory.GetLogicalDrives();
        drives=string.Join('|',roots);
        Tree.Items.Clear();
        foreach(var root in roots)Tree.Items.Add(Node(root,true,true));
        if(album!=null){
            if(!album.Folder.StartsWith(@"\\") && !roots.Contains(Path.GetPathRoot(album.Folder),StringComparer.OrdinalIgnoreCase)){
                thumbs.Cancel();selection.Cancel();Back();album.Dispose();album=null;Files.ItemsSource=null;visible=[];sorted=[];
                Status.Text="저장장치 연결이 해제되었습니다.";
            }else HighlightPath(album.Folder);
        }
    }
    TreeViewItem Node(string path,bool folder,bool drive=false)
    {
        var item=new TreeViewItem{Tag=path,ToolTip=path};
        var header=new StackPanel{Orientation=Orientation.Horizontal};
        var icon=new TextBlock{FontFamily=new FontFamily("Segoe MDL2 Assets"),Margin=new Thickness(0,1,7,0)};
        icon.SetResourceReference(ForegroundProperty,"Rose");
        icon.Text=drive?new DriveInfo(path).DriveType switch {DriveType.Network=>"\uE968",DriveType.Removable=>"\uE88E",_=>"\uEDA2"}:folder?"\uE8B7":"\uE8A5";
        header.Children.Add(icon);
        header.Children.Add(new TextBlock{Text=drive?path:Path.GetFileName(path),TextTrimming=TextTrimming.CharacterEllipsis});
        item.Header=header;
        if(folder){
            item.Items.Add("…");
            item.Expanded+=async(_,e)=>{e.Handled=true;await Populate(item);};
        }
        return item;
    }
    readonly Dictionary<TreeViewItem,Task> loading=[];
    async Task Populate(TreeViewItem node)
    {
        if(loading.TryGetValue(node,out var pending)){await pending;return;}
        if(node.Items.Count!=1 || node.Items[0] is not string)return;
        var task=Fill(node);loading[node]=task;
        try{await task;}finally{loading.Remove(node);}
    }
    async Task Fill(TreeViewItem node)
    {
        string path=(string)node.Tag;
        bool hidden=HiddenFiles.IsChecked;
        try{
            var entries=await Task.Run(()=>Album.Children(path).Where(f=>hidden || (!f.Name.StartsWith('.') && !f.Attributes.HasFlag(FileAttributes.Hidden)))
                .OrderByDescending(f=>f is DirectoryInfo).ThenBy(f=>f.Name,Natural).ToArray());
            node.Items.Clear();
            foreach(var f in entries){
                node.Items.Add(Node(f.FullName,f is DirectoryInfo));
                if(node.Items.Count%80==0)await Dispatcher.Yield(DispatcherPriority.Background);
            }
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException){node.Items.Clear();}
    }
    bool syncing;
    async void HighlightPath(string path)
    {
        var root=Path.GetPathRoot(path)!;
        var node=Tree.Items.OfType<TreeViewItem>().FirstOrDefault(n=>string.Equals((string)n.Tag,root,StringComparison.OrdinalIgnoreCase));
        if(node==null)return;
        foreach(var part in path[root.Length..].Split(Path.DirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries)){
            await Populate(node);
            if(album?.Folder!=path)return;
            node.IsExpanded=true;
            node=node.Items.OfType<TreeViewItem>().FirstOrDefault(n=>string.Equals(Path.GetFileName((string)n.Tag),part,StringComparison.OrdinalIgnoreCase));
            if(node==null)return;
        }
        syncing=true;node.IsSelected=true;node.BringIntoView();syncing=false;
    }
    void FolderSelected(object s,RoutedPropertyChangedEventArgs<object> e)
    {
        if(syncing || busy || e.NewValue is not TreeViewItem node)return;
        var path=(string)node.Tag;
        if(node.Items.Count>0 || Directory.Exists(path)){if(album?.Folder!=path)Open(path);}
        else if(visible.FirstOrDefault(p=>album?.PathOf(p.Name)==path) is {} p){Files.SelectedItem=p;Files.ScrollIntoView(p);}
    }
}
