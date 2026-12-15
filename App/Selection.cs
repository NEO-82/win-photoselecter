using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace JS;

public partial class MainWindow
{
    static T? Descendant<T>(DependencyObject target) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(target);i++)
        {
            var child=VisualTreeHelper.GetChild(target,i);
            if(child is T match)return match;
            if(Descendant<T>(child) is {} nested)return nested;
        }
        return null;
    }
    static T? Ancestor<T>(object? obj) where T:DependencyObject
    {
        for(var p=obj as Visual;p!=null;p=VisualTreeHelper.GetParent(p) as Visual)
            if(p is T result)return result;
        return null;
    }
    ListBoxItem? Hit(object obj)=>ItemsControl.ContainerFromElement(Files,(DependencyObject)obj) as ListBoxItem;
    HashSet<Photo>? original;
    Photo? pressed;
    bool group;
    double originY;
    ScrollViewer Scroller=>Descendant<ScrollViewer>(Files)!;
    void Begin(object s,MouseButtonEventArgs e)
    {
        if(e.ClickCount!=1 || Ancestor<System.Windows.Controls.Primitives.ScrollBar>(e.OriginalSource)!=null)return;
        start=e.GetPosition(Files);
        pressed=Hit(e.OriginalSource)?.Content as Photo;
        group=pressed!=null && Files.SelectedItems.Count>1 && Files.SelectedItems.Contains(pressed) && Keyboard.Modifiers==ModifierKeys.None;
        if(group)e.Handled=true;
        if(pressed!=null)return;
        original=Files.SelectedItems.Cast<Photo>().ToHashSet();
        originY=start.Y+Scroller.VerticalOffset;
        if(Keyboard.Modifiers==ModifierKeys.None)Files.UnselectAll();
        Files.CaptureMouse();e.Handled=true;
    }
    void End(object s,MouseButtonEventArgs e)
    {
        if(group && pressed!=null){Files.UnselectAll();Files.SelectedItem=pressed;}
        if(original!=null){Files.ReleaseMouseCapture();e.Handled=true;}
        original=null;pressed=null;group=false;Guide.Visibility=Visibility.Collapsed;
    }
    void Scroll(Point pt)
    {
        var scroll=Scroller;
        if(pt.Y<28)scroll.ScrollToVerticalOffset(scroll.VerticalOffset-22);
        if(pt.Y>Files.ActualHeight-28)scroll.ScrollToVerticalOffset(scroll.VerticalOffset+22);
    }
    void Draw(Rect rect)
    {
        Canvas.SetLeft(Guide,rect.X);Canvas.SetTop(Guide,rect.Y);
        Guide.Width=rect.Width;Guide.Height=rect.Height;Guide.Visibility=Visibility.Visible;
    }
    void Drag(object s,MouseEventArgs e)
    {
        if(e.LeftButton!=MouseButtonState.Pressed){pressed=null;original=null;return;}
        var pt=e.GetPosition(Files);
        if(original!=null)
        {
            Scroll(pt);
            var scroll=Scroller;
            Draw(new Rect(new Point(start.X,originY-scroll.VerticalOffset),pt));
            var box=new Rect(new Point(start.X,originY),new Point(pt.X,pt.Y+scroll.VerticalOffset));
            var size=ThumbSize.Value;
            int cols=Math.Max(1,(int)(scroll.ViewportWidth/size));
            var next=Keyboard.Modifiers==ModifierKeys.None?new HashSet<Photo>():new HashSet<Photo>(original);
            for(int i=Math.Max(0,(int)(box.Top/size)*cols);i<visible.Count && i/cols*size<=box.Bottom;i++)
            {
                var cell=new Rect(i%cols*size+5,i/cols*size+5,size-10,size-10);
                if(box.IntersectsWith(cell) && !next.Add(visible[i]) && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))next.Remove(visible[i]);
            }
            refreshing=true;
            var current=Files.SelectedItems.Cast<Photo>().ToHashSet();
            foreach(var item in current.Except(next))Files.SelectedItems.Remove(item);
            foreach(var item in next.Except(current))Files.SelectedItems.Add(item);
            refreshing=false;Count();
            if(Current!=lastPreview){lastPreview=Current;Display();}
            e.Handled=true;
            return;
        }
        if(pressed==null || Files.SelectedItems.Count==0 || (start-pt).Length<6)return;
        pressed=null;group=false;
        var paths=Paths();
        if(paths.Length==0)return;
        var data=new DataObject(DataFormats.FileDrop,paths);
        dragging=Files.SelectedItems.Cast<Photo>().All(p=>p.Picture);
        try{DragDrop.DoDragDrop(Files,data,DragDropEffects.Copy);}
        finally{dragging=false;Guide.Visibility=Visibility.Collapsed;}
    }
    Photo? lastPreview;
    bool dragging;
    void Leave(object s,DragEventArgs e)=>Guide.Visibility=Visibility.Collapsed;
    int Boundary(DragEventArgs e)
    {
        if(!dragging || album==null || album.ReadOnly)return -1;
        var item=Hit(e.OriginalSource);
        if(item?.Content is not Photo {Picture:true} target)return -1;
        var after=e.GetPosition(item).X>=item.ActualWidth/2;
        var point=item.TranslatePoint(new Point(after?item.ActualWidth-2:0,5),Files);
        Draw(new Rect(point.X,point.Y,3,item.ActualHeight-10));
        return sorted.IndexOf(target)+(after?1:0);
    }
    void Over(object s,DragEventArgs e)
    {
        Guide.Visibility=Visibility.Collapsed;
        Scroll(e.GetPosition(Files));
        if(Boundary(e)<0){CopyOver(s,e);return;}
        e.Effects=DragDropEffects.Copy;e.Handled=true;
    }
    async Task Reorder(int boundary)
    {
        var next=Album.Move(sorted,Files.SelectedItems.Cast<Photo>().Select(p=>p.Name).ToHashSet(),boundary);
        if(next.SequenceEqual(sorted))return;
        await SaveOrder(next,true);
        mode=CustomName;reverse=false;ShowList();
    }
    async void DropPhotos(object s,DragEventArgs e)
    {
        var boundary=Boundary(e);
        Guide.Visibility=Visibility.Collapsed;e.Handled=true;
        if(album==null)return;
        if(boundary>=0){await Run(()=>Reorder(boundary));return;}
        if(Hit(e.OriginalSource)?.Content is Photo {Directory:true} folder)DropFiles(e,album.PathOf(folder.Name));
        else if(!dragging)DropFiles(e,album.Folder);
    }
    Point treePoint;
    void TreeDrag(object s,MouseEventArgs e)
    {
        if(e.LeftButton!=MouseButtonState.Pressed){treePoint=e.GetPosition(Tree);return;}
        if((treePoint-e.GetPosition(Tree)).Length<8 || Ancestor<TreeViewItem>(e.OriginalSource) is not {Tag:string path,IsSelected:true} node || Path.GetPathRoot(path)==path)return;
        DragDrop.DoDragDrop(node,new DataObject(DataFormats.FileDrop,new[]{path}),DragDropEffects.Copy);
    }
    void TreeDrop(object s,DragEventArgs e)
    {
        if(Ancestor<TreeViewItem>(e.OriginalSource)?.Tag is string path && Directory.Exists(path))DropFiles(e,path);
    }
}
