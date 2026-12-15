using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace JS;
public partial class MainWindow
{
    sealed record Row(string Original,string Name,string Status);
    Window RenameDialog(Album a, out Func<Task<Change[]>> prepare)
    {
        var selected=Files.SelectedItems.Cast<Photo>().Where(p=>p.Picture).ToHashSet();
        var panel=new DockPanel{Margin=new Thickness(20)};
        var dialog=new Window{Owner=this,Title="일괄 이름 변경 — J♡S",Content=panel,Width=850,Height=600,
            MinWidth=610,MinHeight=420,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background,Foreground=Foreground};
        dialog.Resources=Resources;
        void Top(UIElement element){DockPanel.SetDock(element,Dock.Top);panel.Children.Add(element);}
        var subset=new RadioButton{Content=$"선택한 파일만 변경 ({selected.Count}장)",IsEnabled=selected.Count>0,IsChecked=selected.Count>0,Foreground=Foreground};
        var all=new RadioButton{Content=$"현재 폴더 전체 변경 ({sorted.Count}장) · 필터와 숨김 여부 무관",IsChecked=selected.Count==0,Foreground=Foreground,Margin=new Thickness(0,7,0,8)};
        Top(subset);Top(all);
        var fields=new WrapPanel();
        Top(fields);
        void Field(string label,Control input)
        {
            var column=new StackPanel{Width=125,Margin=new Thickness(0,5,12,8)};
            column.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,0,0,5)});
            input.Height=26;column.Children.Add(input);fields.Children.Add(column);
        }
        var prefix=new TextBox{Text="KJG"};var suffix=new TextBox();var start=new TextBox{Text="1"};
        var digits=new ComboBox{ItemsSource=Enumerable.Range(1,12),SelectedIndex=3};
        Field("접두어",prefix);Field("시작 번호",start);Field("자릿수",digits);Field("접미어",suffix);
        var presets=new WrapPanel();Top(presets);
        foreach(var (label,left,right) in new[]{("KJG","KJG",""),("번호만","",""),("소괄호 번호","(",")"),("대괄호 번호","[","]")}){
            var b=new Button{Content=label};
            b.Click+=(_,_)=>{prefix.Text=left;suffix.Text=right;};
            presets.Children.Add(b);
        }
        var summary=new TextBlock{Margin=new Thickness(0,10,0,10)};Top(summary);
        var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};
        DockPanel.SetDock(actions,Dock.Bottom);panel.Children.Add(actions);
        var apply=new Button{Content="이름 변경 실행"};
        apply.Click+=(_,_)=>dialog.DialogResult=true;
        actions.Children.Add(new Button{Content="닫기",IsCancel=true});actions.Children.Add(apply);
        var table=new DataGrid{AutoGenerateColumns=false,IsReadOnly=true,CanUserSortColumns=false,HeadersVisibility=DataGridHeadersVisibility.Column,
            RowBackground=(Brush)FindResource("CanvasFill"),Foreground=Foreground,Background=Background,GridLinesVisibility=DataGridGridLinesVisibility.None,RowHeight=25};
        foreach(var (label,prop) in new[]{("기존 파일명","Original"),("변경 예정 파일명","Name"),("충돌 / 상태","Status")})
            table.Columns.Add(new DataGridTextColumn{Header=label,Binding=new System.Windows.Data.Binding(prop),Width=new DataGridLength(1,DataGridLengthUnitType.Star)});
        panel.Children.Add(table);
        Photo[] list=[];
        void Update(object? s,RoutedEventArgs e)
        {
            list=sorted.Where(p=>all.IsChecked==true || selected.Contains(p)).ToArray();
            var occupied=a.Order.Except(list).Concat(a.Other).Select(p=>p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var valid=long.TryParse(start.Text,out var first) && first>=0 && first<=long.MaxValue-list.Length;
            var rows=list.Select((p,i)=>{
                var name=prefix.Text+(first+i).ToString("D"+digits.SelectedItem)+suffix.Text+Path.GetExtension(p.Name);
                var message=!valid?"번호 오류":name.IndexOfAny(Path.GetInvalidFileNameChars())>=0?"사용 불가":!occupied.Add(name)?"이름 충돌":"준비";
                return new Row(p.Name,name,message);
            }).ToArray();
            table.ItemsSource=rows;
            apply.IsEnabled=rows.Length>0 && rows.All(r=>r.Status=="준비");
            summary.Text=$"{mode}  ·  {list.Length}장   /   실행 전 원본과 이름 충돌을 다시 확인합니다.";
        }
        subset.Checked+=Update;all.Checked+=Update;digits.SelectionChanged+=Update;
        foreach(var input in new[]{prefix,suffix,start})input.TextChanged+=Update;
        Update(null,new());
        prepare=()=>{
            var left=prefix.Text;var right=suffix.Text;var first=long.Parse(start.Text);var count=(int)digits.SelectedItem;
            return Task.Run(()=>a.Preview(list,left,first,count,right));
        };
        return dialog;
    }
    async void Rename(object s,RoutedEventArgs e)
    {
        if(album is not {ReadOnly:false,Pending:false} a || sorted.Count==0 || busy)return;
        var dialog=RenameDialog(a,out var prepare);
        if(dialog.ShowDialog()!=true)return;
        await Run(async()=>{
            var plan=await prepare();
            if(MessageBox.Show(this,$"다른 파일 작업을 종료했나요? {plan.Length}장의 이름을 변경합니다.","J♡S",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            var focus=plan.FirstOrDefault(r=>r.Photo==Current)?.Target;
            previous=null;thumbs.Cancel();thumbs=new();selection.Cancel();
            try {await Task.Run(()=>a.Rename(plan));}
            catch(Exception ex) {MessageBox.Show(this,ex.Message,"J♡S");await Recover();}
            if(a.Pending){Files.ItemsSource=null;return;}
            dates.Clear();if(mode=="촬영 시간순")await ReadDates();
            ShowList(focus,false);RefreshTree();
        });
    }
}
