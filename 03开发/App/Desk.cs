using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
namespace Harbor;

public partial class Shell
{
    string? currentFolder,rootFolder;
    List<DeskItem> listing=[];
    bool inDesk=>page==4;
    void WelcomeNav(object sender,RoutedEventArgs e)=>Navigate(int.Parse((string)((Button)sender).Tag));
    void DrawPins()
    {
        Pins.Children.Clear();
        foreach(string path in Places().Where(x=>settings.Maps.Contains(x)||x==settings.Source))
        {
            var b=new Button{Content=new TextBlock{Text=(path==settings.Source?"收件箱":Path.GetFileName(path)),TextTrimming=TextTrimming.CharacterEllipsis,FontSize=13},ToolTip=path,Style=(Style)FindResource("Nav")};
            b.Click+=async(_,_)=>await OpenDesk(path,true);
            Pins.Children.Add(b);
        }
        if(Pins.Children.Count==0)Pins.Children.Add(new TextBlock{Text="打开目录后点「收藏」",Margin=new Thickness(12,3,0,0),Foreground=Brushes.SlateGray,FontSize=12});
    }
    void DeskLayout()
    {
        bool empty=currentFolder==null;
        Welcome.Visibility=empty?Visibility.Visible:Visibility.Collapsed;
        DeskArea.Visibility=!empty?Visibility.Visible:Visibility.Collapsed;
        DeskPick.Visibility=inDesk&&!empty?Visibility.Visible:Visibility.Collapsed;
        StorageButton.Visibility=page==0&&!demo?Visibility.Visible:Visibility.Collapsed;
        SampleButton.Visibility=inDesk&&empty&&!demo?Visibility.Collapsed:Visibility.Visible;
        DrawPins();
        if(!inDesk)return;
        Heading.Text=empty?"我的文件":Path.GetFileName(currentFolder);
        Heading.ToolTip=currentFolder;
        Intro.Text=empty?"在本机整理文件，所有更改由你确认。":$"{listing.Count} 项   /   {listing.Count(x=>x.IsFolder)} 个文件夹   /   {listing.Count(x=>x.Block!=null)} 项受保护";
        Notice(empty?"文件留在本机。选定目录前不会读取任何文件列表。":"双击进入文件夹，按 Ctrl 或 Shift 多选。受保护项仅供查看。");
    }
    async Task OpenDesk(string path,bool reset)
    {
        if(!inDesk){Navigate(4);if(!inDesk)return;}
        await Work(async()=>{
            path=Clean(path);
            LimitDemo(path);
            if(!reset&&rootFolder!=null&&!Guard.Under(path,rootFolder))throw new IOException("请重新选择上级目录");
            Notice("正在读取目录…");
            var data=await Task.Run(()=>engine.Browse(path));
            if(reset||rootFolder==null)rootFolder=path;
            currentFolder=path;
            listing=data;
            PathBox.Text=path;PathBox.CaretIndex=path.Length;PathBox.ScrollToEnd();
            GoUp.IsEnabled=!Guard.Same(rootFolder,path);
            PinDir.Content=settings.Maps.Contains(path,StringComparer.OrdinalIgnoreCase)?"取消收藏":"收藏";
            DeskQuery.Text="";DeskLayout();FilterFiles();
        });
    }
    async void ChooseDesk(object sender,RoutedEventArgs e)
    {
        if(Pick("打开需要管理的文件夹") is string path)await OpenDesk(path,true);
    }
    async void ReloadDesk(object sender,RoutedEventArgs e){if(currentFolder!=null)await OpenDesk(currentFolder,false);}
    async void UpFolder(object sender,RoutedEventArgs e){if(GoUp.IsEnabled&&currentFolder!=null)await OpenDesk(Path.GetDirectoryName(currentFolder)!,false);}
    void TogglePin(object sender,RoutedEventArgs e)=>Safe(()=>{
        if(currentFolder==null)return;
        var remove=settings.Maps.Contains(currentFolder,StringComparer.OrdinalIgnoreCase);
        SaveMaps(remove?settings.Maps.Where(m=>!Guard.Same(currentFolder,m)).ToArray():[..settings.Maps,currentFolder]);
        PinDir.Content=remove?"收藏":"取消收藏";DrawPins();
        Notice(remove?"已移除收藏与附加映射，原件不变。":"已加入常用位置和文件分区搜索范围。");
    });
    void DragFolder(object sender,DragEventArgs e){e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Link:DragDropEffects.None;e.Handled=true;}
    async void DropFolder(object sender,DragEventArgs e)
    {
        e.Handled=true;
        if(e.Data.GetData(DataFormats.FileDrop) is string[] {Length:1} files && Guard.Syntax(files[0])==null && Directory.Exists(files[0]))await OpenDesk(files[0],true);
        else Notice("请拖入一个本机文件夹。");
    }
    void LocalFilter(object sender,TextChangedEventArgs e){if(ready)FilterFiles();}
    void FilterFiles()
    {
        var query=DeskQuery.Text.Trim();
        QueryTip.Visibility=query.Length==0?Visibility.Visible:Visibility.Hidden;
        var rows=listing.Where(x=>x.Name.Contains(query,StringComparison.CurrentCultureIgnoreCase)).ToList();
        DeskList.ItemsSource=rows;
        Nothing.Text=rows.Count!=0?"":query.Length==0?"空文件夹 · 可以在这里新建分组":"没有匹配项";
        Nothing.IsHitTestVisible=false;
        SelectionState();
    }
    DeskItem[] Chosen()=>DeskList.SelectedItems.Cast<DeskItem>().ToArray();
    void SelectionState()
    {
        var items=Chosen();
        bool ok=items.Length>0&&items.All(x=>x.Editable);
        EditName.IsEnabled=ok&&items.Length==1;
        GroupFiles.IsEnabled=MoveFiles.IsEnabled=ok;
        SelectedCount.Text=items.Length==0?$"共 {DeskList.Items.Count} 项":$"选中 {items.Length} 项";
        if(items.FirstOrDefault(x=>x.Block!=null) is DeskItem blocked)Notice($"{blocked.Name}    ·    {blocked.Block}");
        else if(items.Length>0)Notice(items.Length==1?items[0].FullPath:$"已选 {items.Length} 项。{(ok?"可以移动，或放入新的分组。":"选区包含受保护项。")}");
    }
    void DeskSelect(object sender,SelectionChangedEventArgs e){if(ready)SelectionState();}
    async void DeskOpen(object sender,RoutedEventArgs e)
    {
        if(e is MouseButtonEventArgs m&&ItemsControl.ContainerFromElement(DeskList,m.OriginalSource as DependencyObject) is not DataGridRow)return;
        if(DeskList.SelectedItem is not DeskItem x)return;
        if(x.Block!=null){Notice(x.Block);return;}
        if(x.IsFolder)await OpenDesk(x.FullPath,false);
        else Safe(()=>Reveal(x.FullPath));
    }
    void LocateClick(object sender,RoutedEventArgs e)=>Safe(()=>{
        if(DeskList.SelectedItem is DeskItem {Block:null} item)Reveal(item.FullPath);
        else if(currentFolder!=null)Reveal(currentFolder);
    });
    void DeskKeys(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.F2&&EditName.IsEnabled)EditClick(sender,e);
        else if(e.Key==Key.Enter)DeskOpen(sender,e);
        else if(e.Key==Key.Back)UpFolder(sender,e);
        else if(e.Key==Key.F5)ReloadDesk(sender,e);
        else return;
        e.Handled=true;
    }
    async void OrganizeHit(object sender,RoutedEventArgs e)
    {
        if(FileGrid.SelectedItem is not Found f){Notice("请先选中一条搜索结果。");return;}
        var folder=Path.GetDirectoryName(f.FullPath)!;
        await OpenDesk(folder,true);
        var item=listing.FirstOrDefault(x=>Guard.Same(x.FullPath,f.FullPath));
        if(item==null){Notice("文件可能已移走。请刷新搜索结果。");return;}
        DeskList.SelectedItem=item;DeskList.ScrollIntoView(item);
    }
    void FocusRightRow(object sender,MouseButtonEventArgs e)
    {
        if(e.OriginalSource is DependencyObject obj&&ItemsControl.ContainerFromElement(DeskList,obj) is DataGridRow row&&!row.IsSelected)
        {DeskList.UnselectAll();row.IsSelected=true;}
    }
    void RightMenu(object sender,ContextMenuEventArgs e)
    {
        if(DeskList.SelectedItems.Count==0){e.Handled=true;return;}
        var choices=DeskList.ContextMenu!.Items.OfType<MenuItem>().ToArray();
        choices[0].IsEnabled=EditName.IsEnabled;
        choices[1].IsEnabled=MoveFiles.IsEnabled;
        choices[2].IsEnabled=GroupFiles.IsEnabled;
    }
    void CopyPath(object sender,RoutedEventArgs e)=>Safe(()=>{
        var files=Chosen();
        if(files.Length==0)return;
        Clipboard.SetText(string.Join(Environment.NewLine,files.Select(f=>f.FullPath)));
        Notice($"已复制 {files.Length} 个路径。");
    });
    void EditClick(object sender,RoutedEventArgs e)=>Manage("重命名");
    void GroupClick(object sender,RoutedEventArgs e)=>Manage("新建分组");
    void MoveClick(object sender,RoutedEventArgs e)=>Manage("移动文件");
    void MakeClick(object sender,RoutedEventArgs e)=>Manage("新建文件夹");

    (CancellationToken,IProgress<string>) BeginTransfer()
    {
        cancellation=new();
        var current=cancellation;
        CancelButton.Content="停止后续操作";
        CancelButton.Visibility=Visibility.Visible;
        Notice("正在核对来源与目标位置…");
        return (current.Token,new Progress<string>(line=>{ if(current==cancellation)Notice(line); }));
    }
    async void Manage(string action)
    {
        if(currentFolder==null||busy)return;
        string here=currentFolder;
        bool create=action=="新建文件夹",rename=action=="重命名",move=action=="移动文件";
        DeskItem[] chosen=create?[]:Chosen();
        if(!create&&(chosen.Length==0||chosen.Any(i=>!i.Editable)||rename&&chosen.Length!=1))return;
        if(monitor.Active){Pause();Notice("手动编辑前已暂停托管。");}
        await Work(async()=>{
            bool folderName=rename&&chosen[0].IsFolder;var dialog=new Window{Title=action,Width=540,SizeToContent=SizeToContent.Height,Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,Background=Brushes.White,FontFamily=FontFamily,FontSize=14,Foreground=Foreground};
            var content=new StackPanel{Margin=new(26,22,26,22)};dialog.Content=content;
            content.Children.Add(new TextBlock{Text=action,FontWeight=FontWeights.Bold,FontSize=21});
            var summary=new TextBlock{Text=here,Style=(Style)FindResource("Lead")};content.Children.Add(summary);
            if(!create)content.Children.Add(new ScrollViewer{MaxHeight=118,Margin=new(0,12,0,0),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                Content=new TextBlock{Text=string.Join("\n",chosen.Select(x=>x.Name)),TextWrapping=TextWrapping.Wrap,LineHeight=22}});
            content.Children.Add(new TextBlock{Text=move?"目标文件夹":rename?(folderName?"新文件夹名称":"新名称（保留扩展名）"):create?"文件夹名称":"分组名称 · 将所选文件移入新文件夹",Margin=new(0,18,0,8),FontWeight=FontWeights.DemiBold});
            var line=new DockPanel();content.Children.Add(line);
            var input=new TextBox{Style=(Style)FindResource(typeof(TextBox)),Text=rename?chosen[0].Name:"",MinHeight=40};
            if(move)
            {
                var browse=new Button{Content="浏览…",Style=(Style)FindResource(typeof(Button)),Margin=new(0)};
                browse.Click+=(_,_)=>{var picker=new Microsoft.Win32.OpenFolderDialog{Title="选择目标文件夹（本机 NTFS，可跨盘）"};if(picker.ShowDialog(dialog)==true)input.Text=picker.FolderName;};
                DockPanel.SetDock(browse,Dock.Right);line.Children.Add(browse);
            }
            line.Children.Add(input);
            if(move)
            {
                var quick=new WrapPanel{Margin=new(0,8,0,0)};
                foreach(string dir in listing.Where(x=>x.IsFolder&&x.Block==null).Select(x=>x.FullPath).Concat(Places()).Where(x=>!chosen.Any(i=>i.IsFolder&&Guard.Under(x,i.FullPath))&&!Guard.Same(x,here)&&Directory.Exists(x)).Distinct(StringComparer.OrdinalIgnoreCase).Take(5))
                {
                    var shortcut=new Button{Style=(Style)FindResource(typeof(Button)),Content=Path.GetFileName(dir),ToolTip=dir,Padding=new(9,5,9,5),Margin=new(0,2,6,2),MaxWidth=160};
                    shortcut.Click+=(_,_)=>input.Text=dir;quick.Children.Add(shortcut);
                }
                content.Children.Add(quick);
            }
            var hint=new TextBlock{Style=(Style)FindResource("Lead"),Text=create?"同名时不会替换已有目录。":"同名跳过，不合并目录。子项受保护时跳过整个文件夹。"};
            if(move)input.TextChanged+=(_,_)=>{
                string entered=Clean(input.Text);
                hint.Foreground=Brushes.SlateGray;
                hint.Text=entered.Length>=3&&!Guard.Same(entered[..3],here[..3])
                    ?"跨盘移动 · 先复制并校验 SHA-256，再清理来源。权限继承目标目录，同名不覆盖。"
                    :"同盘移动 · 保留文件身份。同名不合并，受保护子项会阻止整个文件夹移动。";
            };
            content.Children.Add(hint);
            var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,20,0,0)};
            var no=new Button{Content="取消",IsCancel=true,Style=(Style)FindResource(typeof(Button))};
            var yes=new Button{Content=move?$"移动 {chosen.Length} 项":rename?"保存新名称":create?"创建文件夹":$"创建并移入 {chosen.Length} 项",Style=(Style)FindResource("Primary"),Margin=new(0)};
            actions.Children.Add(no);actions.Children.Add(yes);content.Children.Add(actions);
            string value="";
            yes.Click+=(_,_)=>{
                try
                {
                    value=move?Clean(input.Text):input.Text;
                    if(move)
                    {
                        LimitDemo(value);
                        if(Guard.Unsafe(value) is string problem)throw new IOException(problem);
                        if(!Directory.Exists(value)||Guard.Same(value,here))throw new IOException("请选择另一个已有文件夹。");
                        if(chosen.Any(x=>x.IsFolder&&Guard.Under(value,x.FullPath)))throw new IOException("文件夹不能移入自身或下级目录。");
                    }
                    else
                    {
                        if(NameCheck.Error(value) is string error)throw new IOException(error);
                        if(rename&&!folderName&&!String.Equals(Path.GetExtension(value),Path.GetExtension(chosen[0].Name),StringComparison.OrdinalIgnoreCase))throw new IOException("请保留原文件扩展名。");
                        var path=Path.Combine(here,value);
                        if(File.Exists(path)||Directory.Exists(path))throw new IOException("名称已被占用，请换一个名称。");
                    }
                    dialog.DialogResult=true;
                }
                catch(Exception ex){hint.Text=Guard.Describe(ex);hint.Foreground=Brushes.Firebrick;}
            };
            dialog.Loaded+=(_,_)=>{input.Focus();if(rename)input.Select(0,folderName?input.Text.Length:Path.GetFileNameWithoutExtension(input.Text).Length);};
            if(dialog.ShowDialog()!=true)return;
            var (stop,progress)=BeginTransfer();
            var results=await Task.Run(()=>{
                string dest=move?value:rename?here:engine.CreateGroup(here,value);
                return create?new List<Entry>():engine.Organize(here,chosen,dest,rename?value:null,stop,progress);
            });
            InvalidatePlans();
            listing=await Task.Run(()=>engine.Browse(here));
            DeskQuery.Text="";DeskLayout();FilterFiles();
            if(create)Notice("已创建文件夹  ·  "+value);
            else Report(results,stop.IsCancellationRequested?"已停止后续处理":action);
        });
    }
}

