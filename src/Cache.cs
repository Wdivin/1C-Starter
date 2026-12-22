namespace Starter;

static class Cache
{
    internal record Target(Guid Id,string Path,bool Local);
    internal static bool Matches(Target target,HashSet<Guid>? selected,bool local,bool roaming)=>
        (selected==null || selected.Contains(target.Id)) && (target.Local?local:roaming);
    internal record Size(long Bytes,long Profiles,int Skipped);
    public static string Format(long bytes)=>bytes switch
    {
        >=1L<<30=>$"{bytes/1073741824d:N2} ГБ",
        >=1L<<20=>$"{bytes/1048576d:N1} МБ",
        >=1024=>$"{bytes/1024d:N1} КБ",
        _=>$"{bytes} Б"
    };

    public static IEnumerable<Target> Find()
    {
        foreach(var folder in new[]{Environment.SpecialFolder.LocalApplicationData,Environment.SpecialFolder.ApplicationData})
        {
            var parent=Environment.GetFolderPath(folder);
            if(parent=="")continue;
            foreach(string dir in new[]{"1cv8","1cv82"})
            {
                string root=Path.Combine(parent,"1C",dir);
                if(!Directory.Exists(root))continue;
                foreach(var path in Directory.EnumerateDirectories(root))
                    if(Guid.TryParseExact(Path.GetFileName(path),"D",out var id) && id!=Guid.Empty)
                        yield return new(id,path,folder==Environment.SpecialFolder.LocalApplicationData);
            }
        }
    }

    public static Size Measure(string path)=>Walk(path,false,true);
    public static Size Clear(string path,bool profiles)=>Walk(path,true,profiles);

    // Use the same traversal for estimates and deletion. Never follow directory links.
    static Size Walk(string path,bool clean,bool preserve)
    {
        if(!Guid.TryParseExact(Path.GetFileName(path),"D",out var id) || id==Guid.Empty)
            throw new IOException("Некорректный каталог кеша.");
        long bytes=0,profiles=0;
        int skipped=0;
        static bool Inaccessible(Exception e)=>e is IOException or UnauthorizedAccessException;
        void Visit(DirectoryInfo dir)
        {
            if(dir.Attributes.HasFlag(FileAttributes.ReparsePoint)){skipped++;return;}
            if(File.Exists(Path.Combine(dir.FullName,"1Cv8.1CD"))){skipped++;return;}
            foreach(var e in dir.EnumerateFileSystemInfos())
            {
                try
                {
                    if(e.Attributes.HasFlag(FileAttributes.ReparsePoint)){skipped++;continue;}
                    if(e is DirectoryInfo sub){Visit(sub);continue;}
                    if(e.Extension.Equals(".1cd",StringComparison.OrdinalIgnoreCase)){skipped++;continue;}
                    long n=((FileInfo)e).Length;
                    bool profile=e.Extension.Equals(".pfl",StringComparison.OrdinalIgnoreCase);
                    if(clean && preserve && profile)continue;
                    if(clean)e.Delete();
                    bytes+=n;
                    if(profile)profiles+=n;
                }
                catch(Exception ex) when(Inaccessible(ex)){skipped++;}
            }
            if(clean && !dir.EnumerateFileSystemInfos().Any())dir.Delete();
        }
        try
        {
            var root=new DirectoryInfo(path);
            for(var p=root;p!=null;p=p.Parent)
                if(p.Attributes.HasFlag(FileAttributes.ReparsePoint))return new(0,0,1);
            Visit(root);
        }
        catch(Exception ex) when(Inaccessible(ex)){skipped++;}
        return new(bytes,profiles,skipped);
    }
}

public partial class Main
{
    internal sealed record CacheRow(Cache.Target Target,Cache.Size Size,Base? Item);
    void ClearCache()=>Guard(()=>CacheDialog(true,true,false));
    void QuickCache(bool local,bool roaming)=>Guard(()=>CacheDialog(local,roaming,true));

    async Task CacheDialog(bool local,bool roaming,bool quick)
    {
        var selected=quick?Current:Selected;
        var ids=Multiple?Picked().Select(b=>b.Id).ToHashSet():null;
        if(ids?.Count==0)return;
        var lookup=list.Bases.ToDictionary(x=>x.Id);
        var rows=new List<CacheRow>();
        await Work("Подсчёт размера кеша…",()=>Task.Run(()=>{
            foreach(var d in Cache.Find())
            {
                if(!Cache.Matches(d,ids,local,roaming) || quick && d.Id!=selected!.Id)continue;
                rows.Add(new(d,Cache.Measure(d.Path),lookup.GetValueOrDefault(d.Id)));
            }
        }));
        if(rows.Count==0){Tell("Каталоги кеша не найдены.");return;}
        CacheRow[] chosen;
        bool keep=true;
        if(quick)chosen=rows.ToArray();
        else
        {
            var choice=ChooseCache(rows,selected,ids?.Count);
            if(choice==null)return;
            (chosen,keep)=choice.Value;
        }
        long bytes=chosen.Sum(x=>x.Size.Bytes-(keep?x.Size.Profiles:0));
        var breakdown=chosen.GroupBy(x=>x.Target.Local).Select(g=>
            (g.Key?"Программный":"Пользовательский")+" — "+Cache.Format(g.Sum(r=>r.Size.Bytes-(keep?r.Size.Profiles:0))));
        string warning=chosen.Any(x=>x.Item==null)?"Внимание! Выбраны каталоги вне списка.\n":"";
        if(!Ask($"{warning}Закройте сеансы 1С. Очистить кеш ({Cache.Format(bytes)})?\n"+
            string.Join("\n",breakdown)+(keep?"\nПрофили .pfl сохранятся.":"\nФайлы профилей тоже будут удалены.")+
            "\n\n"+string.Join("\n\n",chosen.GroupBy(x=>x.Target.Id).Select(g=>
                (g.First().Item is {} b?b.Name+" · "+b.Location():g.Key.ToString())+"\n"+string.Join("\n",g.Select(x=>x.Target.Path)))),
            "Очистить",quick?"Очистка кеша · "+selected!.Name:"Очистка кеша",true))return;
        long freed=0;
        int skipped=0;
        await Work("Очистка кеша…",()=>Task.Run(()=>{
            foreach(var row in chosen)
            {
                var result=Cache.Clear(row.Target.Path,keep);
                freed+=result.Bytes;
                skipped+=result.Skipped;
            }
        }));
        Status.Text=$"Кеш очищен. Удалено: {Cache.Format(freed)}";
        if(skipped>0)Tell($"Удалено: {Cache.Format(freed)}. Пропущено занятых файлов, недоступных объектов или ссылок: {skipped}.",true);
    }

    internal static (CacheRow[] Chosen,bool Keep)? ChooseCache(List<CacheRow> rows,Base? selected,int? selectionCount)
    {
        const string current="Выбранная база",known="Все базы списка",other="Нет в списке";
        var scope=Combo(selected==null?[known,other]:[current,known,other],selected==null?known:current);
        scope.SelectedIndex=0;
        var program=Check("Программный (Local)",true);
        var user=Check("Пользовательский (Roaming)",true);
        var protect=Check("Сохранить профили (.pfl)",true);
        var total=Header("");
        var panel=Stack();
        var notice=Label("");
        if(selected?.IsWeb==true)scope.ToolTip="Только кеш клиента 1С. Данные браузера не затрагиваются.";
        var boxes=new Dictionary<CacheRow,CheckBox>();
        var marks=new Dictionary<CacheRow,bool>();
        CacheRow[] Marked()=>boxes.Where(x=>x.Value.IsChecked==true).Select(x=>x.Key).ToArray();
        void CountBytes()
        {
            var picked=Marked();
            total.Text=$"Выбрано каталогов: {picked.Length}     К очистке: {Cache.Format(picked.Sum(r=>r.Size.Bytes-(protect.IsChecked==true?r.Size.Profiles:0)))}";
        }
        void Display()
        {
            foreach(var (row,box) in boxes)marks[row]=box.IsChecked==true;
            boxes.Clear();
            panel.Children.Clear();
            var value=scope.SelectedItem as string;
            notice.Text=value==other?"Эти ID могут принадлежать другим базам. Отметьте нужные каталоги вручную.":
                selectionCount!=null?$"Выбрано баз: {selectionCount}. С кешем: {rows.Select(x=>x.Target.Id).Distinct().Count()}.":
                value==known?"Текущий пользователь Windows — "+Environment.UserName:
                selected?.IsWeb==true?"Только кеш клиента 1С. Данные браузера не затрагиваются.":"";
            notice.Visibility=notice.Text==""?Visibility.Collapsed:Visibility.Visible;
            var visible=rows.Where(row=>(row.Target.Local?program:user).IsChecked==true &&
                (value==current?row.Target.Id==selected?.Id:value==other?row.Item==null:row.Item!=null));
            foreach(var group in visible.GroupBy(row=>row.Target.Id).OrderBy(g=>g.First().Item?.Name).ThenBy(g=>g.Key))
            {
                var item=group.First().Item;
                var heading=Header(item?.Name??group.Key.ToString());
                heading.FontSize=14;
                heading.Margin=new Thickness(6,0,0,0);
                var head=new DockPanel();
                if(item!=null)head.Children.Add(MenuArt.Icon(item.IconTitle)!);
                head.Children.Add(heading);
                var caption=Stack(head);
                if(item!=null)
                {
                    var address=Label(item.Location());
                    address.Foreground=ColorOf("#486275");
                    address.Margin=new Thickness(22,2,0,0);
                    caption.Children.Add(address);
                }
                panel.Children.Add(new Border{Child=caption,Padding=new Thickness(10,6,10,7),Background=ColorOf("#EAF3FA"),
                    BorderBrush=ColorOf("#397DAE"),BorderThickness=new Thickness(3,0,0,0)});
                foreach(var row in group.OrderByDescending(r=>r.Target.Local).ThenBy(r=>r.Target.Path))
                {
                    var t=row.Target;
                    var box=Check(t.Local?"Программный (Local)":"Пользовательский (Roaming)",marks.GetValueOrDefault(row,value!=other));
                    box.ToolTip=t.Path;
                    box.Click+=(_,_)=>CountBytes();
                    boxes.Add(row,box);
                    var size=Label(Cache.Format(row.Size.Bytes)+(row.Size.Skipped>0?" (частично)":""));
                    DockPanel.SetDock(size,Dock.Right);
                    var line=new DockPanel();
                    line.Children.Add(size);
                    line.Children.Add(box);
                    var path=Input(t.Path);
                    path.IsReadOnly=true;
                    path.IsReadOnlyCaretVisible=false;
                    path.Background=Brushes.Transparent;
                    path.BorderThickness=new Thickness(0);
                    path.Foreground=ColorOf("#526578");
                    path.TextWrapping=TextWrapping.Wrap;
                    path.Margin=new Thickness(23,0,4,4);
                    path.Padding=new Thickness(0);
                    path.FontSize=12;
                    path.ToolTip="Выделите путь и нажмите Ctrl+C";
                    panel.Children.Add(new Border{Child=Stack(line,path),Padding=new Thickness(6,1,6,3),
                        BorderBrush=ColorOf("#E9EDF1"),BorderThickness=new Thickness(0,0,0,1)});
                }
            }
            if(boxes.Count==0)panel.Children.Add(Label(value==current && selected!=null?
                $"«{selected.Name}» — нет каталогов по выбранным условиям.":"Нет каталогов по выбранным условиям."));
            CountBytes();
        }
        scope.SelectionChanged+=(_,_)=>Display();
        program.Click+=(_,_)=>Display();
        user.Click+=(_,_)=>Display();
        protect.Click+=(_,_)=>CountBytes();
        Display();
        var body=new DockPanel();
        var top=Stack(selectionCount==null?Field("Область очистки",scope):Header("Только выбранные базы"),Row(program,user),notice);
        var foot=Stack(protect,total);
        DockPanel.SetDock(top,Dock.Top);
        DockPanel.SetDock(foot,Dock.Bottom);
        body.Children.Add(top);
        body.Children.Add(foot);
        body.Children.Add(new ScrollViewer{Content=panel,Background=Brushes.White,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        if(!Dialog("Очистка кеша",body,()=>{
            if(Marked().Length==0)throw new InvalidOperationException("Отметьте каталоги для очистки.");
        },"Далее",680,500))return null;
        return (Marked(),protect.IsChecked==true);
    }
}
