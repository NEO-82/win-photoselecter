using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Runtime.InteropServices;

namespace JS;
public partial class MainWindow
{
    string[] Paths()=>album==null?[]:Files.SelectedItems.Cast<Photo>().Select(p=>album.PathOf(p.Name)).ToArray();
    void SelectAll(object s,RoutedEventArgs e)=>Files.SelectAll();
    void Copy(object s,RoutedEventArgs e)
    {
        var paths=Paths();if(paths.Length==0)return;
        try{
            var files=new System.Collections.Specialized.StringCollection();
            files.AddRange(paths);Clipboard.SetFileDropList(files);
        }catch(ExternalException error){MessageBox.Show(this,error.Message);}
    }
    void Paste(object s,RoutedEventArgs e)
    {
        if(album==null)return;
        try{CopyTo(Clipboard.GetFileDropList().Cast<string>().ToArray(),album.Folder);}
        catch(ExternalException error){MessageBox.Show(this,error.Message);}
    }
    void CopyOver(object s,DragEventArgs e)
    {
        e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?e.AllowedEffects & DragDropEffects.Copy:DragDropEffects.None;
        e.Handled=true;
    }
    void DropFiles(DragEventArgs e,string dest)
    {
        CopyOver(this,e);
        if(e.Effects==DragDropEffects.Copy && e.Data.GetData(DataFormats.FileDrop) is string[] paths)CopyTo(paths,dest);
    }
    CancellationTokenSource? copyCancel;
    async void CopyTo(string[] paths,string dest)
    {
        if(paths.Length==0 || busy || album?.Pending==true)return;
        await Run(async()=>{
            using var cancel=new CancellationTokenSource();
            copyCancel=cancel;
            List<string> errors=[];
            for(int i=0;i<paths.Length;i++)
            {
                Status.Text=$"복사 및 검증 {i+1}/{paths.Length} · Esc 취소 · {paths[i]}";
                try{await Task.Run(()=>Transfer.Copy(paths[i],dest,cancel.Token));}
                catch(OperationCanceledException){errors.Add("취소됨 · 완료된 파일은 유지됩니다.");break;}
                catch(Exception ex){errors.Add(paths[i]+" · "+ex.Message);}
            }
            copyCancel=null;
            if(errors.Count!=0)MessageBox.Show(this,"일부 항목을 복사하지 못했습니다.\n"+string.Join("\n",errors.Take(12)));
            if(album?.Folder==dest){await Task.Run(()=>album.Refresh());previous=null;if(mode=="촬영 시간순")await ReadDates();ShowList();}
            RefreshTree();
        });
    }

    async void Trash(object s,RoutedEventArgs e)
    {
        if(busy || album is not {ReadOnly:false,Pending:false} a || Current is not {Picture:true} current)return;
        Photo[] targets=Viewing?[current]:Files.SelectedItems.Cast<Photo>().Where(p=>p.Picture).ToArray();
        if(MessageBox.Show(this,$"사진 {targets.Length}장을 휴지통으로 이동할까요?\n"+string.Join("\n",targets.Take(6).Select(p=>p.Name)),
            "J♡S",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        await Run(async()=>{
            var rest=visible.Where(p=>p.Picture).Except(targets).ToArray();
            int index=visible.Take(Files.SelectedIndex).Count(p=>p.Picture && !targets.Contains(p));
            var focus=rest.ElementAtOrDefault(Math.Min(rest.Length-1,index))?.Name;
            selection.Cancel();thumbs.Cancel();thumbs=new();previous=null;
            try{
                foreach(var p in targets){
                    await Task.Run(()=>a.CheckSource(p));
                    Recycle.Move(a.PathOf(p.Name));
                }
            }finally{
                await Task.Run(()=>a.Refresh());
                ShowList(focus,false);
            }
        });
    }
}

// The Windows shell must support recycling. No permanent-delete fallback.
static class Recycle
{
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(string path,IntPtr ctx,ref Guid id,[MarshalAs(UnmanagedType.Interface)]out object item);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    static extern int SHQueryRecycleBin(string root,ref Bin info);
    [StructLayout(LayoutKind.Sequential,Pack=1)]struct Bin{public int Size;public long Bytes,Count;}
    [ComImport,Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperation
    {
        void Advise();void Unadvise();void SetOperationFlags(uint flags);
        void SetProgressMessage();void SetProgressDialog();void SetProperties();void SetOwnerWindow();
        void ApplyPropertiesToItem();void ApplyPropertiesToItems();void RenameItem();void RenameItems();
        void MoveItem();void MoveItems();void CopyItem();void CopyItems();
        void DeleteItem([MarshalAs(UnmanagedType.Interface)]object item,IntPtr sink);
        void DeleteItems();void NewItem();void PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)]out bool aborted);
    }
    public static void Move(string path)
    {
        var root=Path.GetPathRoot(path)!;
        Bin bin=new(){Size=Marshal.SizeOf<Bin>()};
        if(new DriveInfo(root).DriveType!=DriveType.Fixed || SHQueryRecycleBin(root,ref bin)!=0)throw new IOException("휴지통을 사용할 수 없는 장치입니다.");
        var iid=new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
        Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path,IntPtr.Zero,ref iid,out var item));
        var op=(IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09"))!)!;
        try{
            op.SetOperationFlags(0x00080000|0x40|0x00000400|0x00100000);
            op.DeleteItem(item,IntPtr.Zero);
            op.PerformOperations();op.GetAnyOperationsAborted(out bool aborted);
            if(aborted || File.Exists(path))throw new IOException("휴지통 이동 중단 "+path);
        }finally{Marshal.ReleaseComObject(item);Marshal.ReleaseComObject(op);}
    }
}
