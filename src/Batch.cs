namespace Starter;

public partial class Main
{
    readonly ContextMenu multipleMenu=new();
    readonly List<Control> singleActions=[];
    string? rangeStart;
    bool selecting;
    bool Multiple=>Bases.SelectedItems.Count>1;
    internal Base[] Picked()=>Bases.SelectedItems.OfType<Entry>().Select(row=>row.Item).OfType<Base>().DistinctBy(x=>x.Id).ToArray();

    void InitBatch(MenuItem normal,ContextMenu context)
    {
        var multipleTop=new MenuItem{Header="Выбранные базы",Visibility=Visibility.Collapsed};
        Menus.Items.Insert(0,multipleTop);
        foreach(ItemsControl parent in new ItemsControl[]{multipleTop,multipleMenu})
        {
            void Add(string title,Action action,string key="")
            {
                var command=CommandItem(title,key);
                command.Click+=(_,_)=>Run(action);
                parent.Items.Add(command);
            }
            Add("Переместить в группу…",MovePicked,"Ctrl+G");
            Add("Добавить в избранное",()=>FavoritePicked(true));
            Add("Убрать из избранного",()=>FavoritePicked(false));
            Add("Назначить версию…",VersionPicked,"Ctrl+Shift+V");
            Add("Очистить кеш…",ClearCache);
            parent.Items.Add(new Separator());
            Add("Снять выделение",CollapseSelection,"Esc");
        }
        Bases.SelectionChanged+=(_,_)=>{
            if(selecting)return;
            var picked=Picked();
            if(Multiple && picked.Length!=Bases.SelectedItems.Count)
            {
                SetSelection(picked.Select(x=>x.Id));
                return;
            }
            if(!Multiple && picked.Length==1)rangeStart=(Bases.SelectedItem as Entry)?.RowKey;
            UpdateSelection();
        };
        void UpdateSelection()
        {
            normal.Visibility=Multiple?Visibility.Collapsed:Visibility.Visible;
            multipleTop.Visibility=Multiple?Visibility.Visible:Visibility.Collapsed;
            Bases.ContextMenu=Multiple?multipleMenu:TreeRow is {Item:null} ?groupMenu:context;
            foreach(var control in singleActions)control.IsEnabled=!Multiple;
            ShowAddress();
        }
        selectionUpdated=UpdateSelection;
    }
    Action? selectionUpdated;

    internal void SetSelection(IEnumerable<Guid> ids,IEnumerable<Entry>? preferred=null)
    {
        var wanted=ids.ToHashSet();
        var entries=Bases.Items.OfType<Entry>();
        var selected=(preferred??[]).Concat(entries).Where(e=>e.Item!=null && wanted.Remove(e.Item.Id)).ToArray();
        selecting=true;
        try
        {
            Bases.UnselectAll();
            foreach(var entry in selected)Bases.SelectedItems.Add(entry);
        }
        finally {selecting=false;selectionUpdated?.Invoke();}
    }

    internal void SelectRange(Entry end,bool extend)
    {
        int start=Bases.Items.IndexOf(Bases.Items.OfType<Entry>().FirstOrDefault(x=>x.RowKey==rangeStart));
        if(start<0)start=Math.Max(0,Bases.SelectedIndex);
        int stop=Bases.Items.IndexOf(end);
        var range=Bases.Items.OfType<Entry>().Skip(Math.Min(start,stop)).Take(Math.Abs(start-stop)+1)
            .Where(x=>x.Item!=null);
        var chosen=(extend?range.Concat(Bases.SelectedItems.OfType<Entry>()):range).ToArray();
        SetSelection(chosen.Select(x=>x.Item!.Id),chosen);
    }
    void CollapseSelection()
    {
        var first=Picked().FirstOrDefault();
        if(first!=null)
        {
            var selected=Bases.SelectedItems.OfType<Entry>().First(e=>e.Item?.Id==first.Id);
            rangeStart=selected.RowKey;
            SetSelection([first.Id],[selected]);
        }
        else Bases.UnselectAll();
        Bases.Focus();
    }

    internal static Library BatchDraft(Library before,Base[] items,Action<Library,Base> update)
    {
        var ids=items.Select(x=>x.Id).ToHashSet();
        var draft=Clone(before);
        if(ids.Count==0 || draft.Bases.Count(b=>ids.Contains(b.Id))!=ids.Count)
            throw new InvalidOperationException("Список изменился. Выберите базы заново.");
        foreach(var b in draft.Bases.Where(x=>ids.Contains(x.Id)))update(draft,b);
        draft.Validate();
        return draft;
    }
    void ApplyBatch(Base[] items,Action<Library,Base> update)
    {
        var draft=BatchDraft(list,items,update);
        if(!Protection.AllowChanges(list,draft))return;
        Store.Save(draft,true,reason:"До групповой операции");
        list=draft;
        Refresh();
    }
    void FavoritePicked(bool value)
    {
        var picked=Picked();
        if(picked.Any(x=>x.Favorite!=value))ApplyBatch(picked,(_,b)=>b.Favorite=value);
    }

    static ScrollViewer Review(Base[] picked)
    {
        var preview=Stack();
        foreach(var b in picked.OrderBy(x=>x.Name))
        {
            var line=Label($"{b.Name}   ·   {b.Version}   ·   {b.Address}");
            line.ToolTip=b.Platform!=""?b.Platform:b.Address;
            preview.Children.Add(line);
        }
        return new(){Content=preview,Background=Brushes.White,MaxHeight=190,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    }

    void MovePicked()
    {
        var picked=Picked();
        var groups=Combo(new TreeLayout(list).Groups.Order(),"",true);
        Dialog("Перемещение баз",Stack(Header($"Выбрано баз: {picked.Length}"),Review(picked),
            Field("Группа",groups,width:95),Label("Можно ввести новую группу. Пустое поле — корень списка.")),()=>{
            string dest=groups.Text.Replace('/','\\').Trim().Trim('\\');
            if(dest.Contains("\\\\") || dest.Count(c=>c=='\\')>60)throw new InvalidDataException("Проверьте название группы.");
            MoveMany(picked,dest);
        },"Переместить",560);
    }

    internal void MoveMany(Base[] picked,string destination)
    {
        if(picked.All(x=>x.Group.Equals(destination,StringComparison.OrdinalIgnoreCase)))return;
        closed.RemoveWhere(g=>g.Equals(destination,StringComparison.OrdinalIgnoreCase) ||
            destination.StartsWith(g+"\\",StringComparison.OrdinalIgnoreCase));
        ApplyBatch(picked,(draft,item)=>{
            if(destination!="" && !draft.Groups.Contains(destination,StringComparer.OrdinalIgnoreCase))
                draft.Groups.Add(destination);
            MoveBase(draft,item.Id,destination);
        });
    }

    internal static void AssignVersion(Base b,string version,bool replaceExe)
    {
        if(b.Platform!="" && !replaceExe)return;
        b.Version=version;
        b.Platform="";
    }

    internal void VersionPicked()
    {
        var picked=Picked();
        int explicitCount=picked.Count(b=>b.Platform!="");
        var version=Combo(new[]{"8.3","8.5"}.Concat(Platform.Installed().Select(x=>x.Release.ToString())),picked[0].Version,true);
        var replace=Check($"Убрать явный путь EXE у {explicitCount} баз и назначить им версию");
        if(explicitCount==0)replace.Visibility=Visibility.Collapsed;
        Dialog("Версия платформы",Stack(Header($"Выбрано баз: {picked.Length}"),Review(picked),
            Field("Ветка или релиз",version),replace,
            Label("Разрядность сохраняется. Записи с явным EXE по умолчанию пропускаются.")),()=>{
            string requested=version.Text.Trim();
            bool clear=replace.IsChecked==true;
            var targets=picked.Where(b=>b.Platform=="" || clear).ToArray();
            if(targets.Length==0)throw new InvalidOperationException("Все выбранные базы используют явный EXE.");
            if(!Regex.IsMatch(requested,@"^8\.(3|5)(\.\d+){0,2}$"))throw new InvalidDataException("Укажите версию 8.3 или 8.5 либо её релиз.");
            var installed=Platform.Installed();
            int unavailable=targets.Count(b=>{var test=Clone(b);test.Version=requested;return !Platform.Matching(test,installed).Any();});
            if(unavailable>0 && !Ask($"Нет подходящей установки на этом компьютере для {unavailable} баз. Сохранить назначение {requested}?"))
                throw new OperationCanceledException();
            ApplyBatch(targets,(_,b)=>AssignVersion(b,requested,clear));
        },"Применить",580);
    }
}
