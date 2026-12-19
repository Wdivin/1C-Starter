namespace Starter;

// One editor for base properties and the backup command. All edits stay on a draft until accepted.
sealed class PlanEditor
{
    readonly List<BackupPlan> plans;
    readonly ComboBox selector=new();
    readonly TextBox name=Input(),prefix=Input(),template=Input(),limit=Input();
    readonly TextBox[] dirs=[Input(),Input(),Input()];
    readonly ComboBox format=Combo(["DT","CF","ZIP"],"DT");
    readonly Base source;
    readonly Button remove;
    readonly TextBlock preview=Label("");
    bool updating;
    public FrameworkElement View {get;}
    public BackupPlan Active=>plans[selector.SelectedIndex];

    public PlanEditor(Base b)
    {
        source=b;
        plans=Clone(b.BackupPlans);
        if(plans.Count==0)plans.Add(BackupPlan.Default(b));
        var add=Btn("+",()=>{
            var copy=Clone(Active);
            copy.Id=Guid.NewGuid();
            copy.Name="Сценарий "+(plans.Count+1);
            plans.Add(copy);
            Select(plans.Count-1);
            name.SelectAll();name.Focus();
        },"Дублировать сценарий");
        remove=Btn("−",()=>{
            if(plans.Count>1 && Ask("Убрать сценарий из настроек базы? Файлы и история сохранятся."))
            {
                plans.RemoveAt(selector.SelectedIndex);
                Select(0);
            }
        },"Убрать сценарий");
        var bar=new DockPanel();
        var buttons=Row(add,remove);
        DockPanel.SetDock(buttons,Dock.Right);
        bar.Children.Add(buttons);bar.Children.Add(selector);
        var section=Stack(Header("Резервное копирование"),Field("Сценарий",bar),
            Field("Название",name),Field("Формат",format),Field("Префикс",prefix),
            Field("Шаблон имени",template),Label("{Prefix}   {IBName}   {Date}   {Time}   {Script}   {Version}"),preview,
            Field("Хранить копий",limit),Label("0 — без лимита. Лимит действует отдельно для каждого каталога."),
            Field("Каталог",dirs[0],Browse(dirs[0])),
            Field("Доп. каталог 1",dirs[1],Browse(dirs[1])),
            Field("Доп. каталог 2",dirs[2],Browse(dirs[2])),
            Label("DT — вся база. CF — только конфигурация. ZIP — файл закрытой базы. Пути без буквы диска считаются от папки стартера."));
        View=section;
        selector.SelectionChanged+=(_,_)=>{if(!updating)ShowPlan();};
        foreach(var t in dirs.Concat([name,prefix,template,limit]))t.TextChanged+=(_,_)=>ReadFields();
        format.SelectionChanged+=(_,_)=>ReadFields();
        Select(Math.Max(0,plans.FindIndex(p=>p.Id==b.SelectedPlan)));
    }

    void Select(int index)
    {
        updating=true;
        selector.Items.Clear();
        foreach(var p in plans)selector.Items.Add(new ComboBoxItem{Content=p.Name});
        selector.SelectedIndex=index;
        remove.IsEnabled=plans.Count>1;
        updating=false;
        ShowPlan();
    }
    void ShowPlan()
    {
        if(selector.SelectedIndex<0)return;
        updating=true;
        var p=Active;
        name.Text=p.Name;prefix.Text=p.Prefix;template.Text=p.Template;
        format.SelectedItem=p.Format;limit.Text=p.Keep.ToString();
        for(int i=0;i<dirs.Length;i++)dirs[i].Text=p.Folders.ElementAtOrDefault(i)??"";
        updating=false;
        ReadFields();
    }
    void ReadFields()
    {
        if(updating || selector.SelectedIndex<0)return;
        var p=Active;
        p.Name=name.Text.Trim();
        ((ComboBoxItem)selector.SelectedItem).Content=p.Name;
        p.Prefix=prefix.Text.Trim();p.Template=template.Text.Trim();
        p.Format=format.SelectedItem as string??"";
        p.Keep=int.TryParse(limit.Text,out int n)?n:-1;
        p.Folders=dirs.Select(x=>x.Text.Trim()).Where(x=>x.Length>0).ToList();
        try {preview.Text=p.FileName(source,DateTime.Now);}
        catch(InvalidDataException ex){preview.Text=ex.Message;}
    }
    public void Apply(Base b)
    {
        ReadFields();
        foreach(var plan in plans)
        {
            try {plan.Validate(b);}
            catch(Exception e){throw new InvalidDataException($"Сценарий «{plan.Name}». "+e.Message);}
        }
        if(plans.Select(p=>p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=plans.Count)
            throw new InvalidDataException("Названия сценариев должны быть разными.");
        b.BackupPlans=plans;
        b.SelectedPlan=Active.Id;
        b.Format=Active.Format;b.Prefix=Active.Prefix;b.BackupDir=Active.Folders[0];
    }
}
