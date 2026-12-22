namespace Starter;

// Compare the final draft: selective restore and legacy import can retain local fields.
sealed class ImportReview
{
    readonly List<(Base Next,Base? Prior)> launch=[];
    sealed record Line(string Field,string? Before=null,string? After=null,bool Restricted=false);
    readonly List<Line> changes=[];
    public bool RequiresTrust=>launch.Count!=0;
    public string Text=>string.Join("\n",changes.Select(x=>x.Field+" "+x.Before+" "+x.After));

    internal static string Display(string? value)
    {
        if(string.IsNullOrEmpty(value))return "—";
        var text=Regex.Replace(value,@"[\p{Cc}\p{Cf}]"," ");
        return Regex.Replace(text,@"(?i)(\b(?:pwd|password|пароль|token)\s*=\s*|/UC\s+)(""[^""]*""|[^\s;]+)","$1••••");
    }

    public ImportReview(Library current,Library draft)
    {
        var before=current.Bases.ToDictionary(x=>x.Id);
        foreach(var next in draft.Bases)
        {
            before.Remove(next.Id,out var old);
            if(old!=null && JsonSerializer.Serialize(old)==JsonSerializer.Serialize(next))continue;
            changes.Add(new((old==null?"Добавить · ":"Изменить · ")+Display(next.Name)));
            int start=changes.Count;
            bool different=old==null || !old.Key.Equals(next.Key,StringComparison.OrdinalIgnoreCase);
            void Change(string title,string? previous,string? value,bool sensitive=false)
            {
                bool restricted=sensitive && !string.IsNullOrEmpty(value) && (different || value!=previous);
                if(restricted || (previous??"")!=(value??""))
                    changes.Add(new(title,Display(previous),Display(value),restricted));
            }
            if(old!=null)Change("Название",old.Name,next.Name);
            Change("Подключение",old?.Address,next.Address);
            Change("Группа",old?.Group,next.Group);
            Change("Назначение",old?.Kind.Title(),next.Kind.Title());
            Change("Версия",old?.Version,next.Version);
            Change("Разрядность",old?.Bits,next.Bits);
            Change("Клиент",old?.Client,next.Client);
            Change("Двойной щелчок",old?.IsWeb==true?old.ActionTitle(false):old?.OpenDesigner==true?"Конфигуратор":"Предприятие",
                next.IsWeb?next.ActionTitle(false):next.OpenDesigner?"Конфигуратор":"Предприятие");
            Change("Конфигурация",old?.Config,next.Config);
            Change("Релиз",old?.Release,next.Release);
            Change("Комментарий",old?.Description,next.Description);
            Change("Избранное",old?.Favorite==true?"Да":"Нет",next.Favorite?"Да":"Нет");
            Change("Вход Windows",old?.WindowsAuth==true?"Да":"Нет",next.WindowsAuth?"Да":"Нет",next.WindowsAuth);
            if(old?.Cipher!=next.Cipher)
                changes.Add(new("Пользователи",old?.Cipher==null?"—":"Сохранены",next.Cipher==null?"Удалить":"Из источника"));
            Change("EXE",old?.Platform,next.Platform,true);
            Change("Обработка",old?.Processing,next.Processing,true);
            Change("Хранилище",old?.Repository,next.Repository,true);
            Change("Параметры",old?.Options,next.Options,true);
            Change("Каталог копий",old?.BackupDir,next.BackupDir);
            static string Plans(Base b)=>string.Join(" · ",b.BackupPlans.Select(p=>
                $"{p.Name} ({p.Format}, лимит {p.Keep}) {string.Join(", ",p.Folders)}"));
            Change("Сценарии",old==null?null:Plans(old),Plans(next));
            if(changes.Count==start)changes.Add(new("Изменятся остальные свойства записи."));
            if(changes.Skip(start).Any(line=>line.Restricted))
                launch.Add((next,different?null:old));
        }
        foreach(var old in before.Values)
            changes.Add(new("Убрать из списка · "+Display(old.Name)+"\n"+Display(old.Address)));
        if(!current.Groups.SequenceEqual(draft.Groups))
        {
            foreach(var name in draft.Groups.Except(current.Groups))changes.Add(new("Добавить группу · "+Display(name)));
            foreach(var name in current.Groups.Except(draft.Groups))changes.Add(new("Убрать группу · "+Display(name)));
        }
        if(!current.TreeOrder.SequenceEqual(draft.TreeOrder))changes.Add(new("Изменится порядок строк в дереве."));
        if(current.FavoritesCollapsed!=draft.FavoritesCollapsed ||
            !current.CollapsedGroups.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(draft.CollapsedGroups))
            changes.Add(new("Будет восстановлено состояние свёрнутых групп."));
        if(current.AutoSave!=draft.AutoSave)changes.Add(new(draft.AutoSave?"Включить автосохранение":"Отключить автосохранение"));
        if(current.Check!=draft.Check)changes.Add(new("Будет использовано другое хранилище паролей."));
    }

    public void Apply(bool trusted)
    {
        foreach(var (next,prior) in launch)
        {
            if(!trusted)
            {
                if(next.Platform!="")next.Platform=prior?.Platform??"";
                if(next.Processing!="")next.Processing=prior?.Processing??"";
                if(next.Options!="")next.Options=prior?.Options??"";
                if(next.Repository!="" && next.Repository!=prior?.Repository)
                    next.Repository=prior!=null && prior.Cipher==next.Cipher?prior.Repository:"";
                if(next.WindowsAuth)next.WindowsAuth=prior?.WindowsAuth==true;
                continue;
            }
            if(next.Platform!="" && !Regex.IsMatch(Path.GetFileName(Full(next.Platform)),@"^1cv8c?\.exe$",RegexOptions.IgnoreCase))
                throw new InvalidDataException("Проверьте путь к клиенту 1С для «"+next.Name+"».");
            Launch.CheckedOptions(next.Options);
        }
    }

    FrameworkElement Table(CheckBox allow)
    {
        var grid=new Grid{Background=Brushes.White};
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(138)});
        grid.ColumnDefinitions.Add(new());
        grid.ColumnDefinitions.Add(new());
        void Add(Line line,bool heading=false)
        {
            int index=grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
            void Cell(int col,string text,bool span=false)
            {
                var label=Label(text);
                label.Margin=new Thickness(8,6,6,6);
                if(span || heading)label.FontWeight=FontWeights.SemiBold;
                label.Foreground=ColorOf(span?"#196493":col==1?"#586772":"#232E38");
                var cell=new Border{Child=label,BorderBrush=ColorOf("#E5EAF0"),BorderThickness=new Thickness(0,0,0,1),
                    Background=span?ColorOf("#EDF5FB"):heading?ColorOf("#F2F4F6"):Brushes.White};
                if(col==2 && line.Restricted)
                {
                    void ShowPermission()=>cell.Background=ColorOf(allow.IsChecked==true?"#E5F4EC":"#FFF1D2");
                    allow.Checked+=(_,_)=>ShowPermission();
                    allow.Unchecked+=(_,_)=>ShowPermission();
                    ShowPermission();
                }
                Grid.SetRow(cell,index);
                Grid.SetColumn(cell,col);
                if(span)Grid.SetColumnSpan(cell,3);
                grid.Children.Add(cell);
            }
            Cell(0,line.Field,line.Before==null);
            if(line.Before!=null){Cell(1,line.Before);Cell(2,line.After!);}
        }
        Add(new("Параметр","Сейчас","Предложено"),true);
        foreach(var line in changes)Add(line);
        if(changes.Count==0)Add(new("Свойства подключений совпадают."));
        return new ScrollViewer{Content=grid,Background=Brushes.White,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    }

    public static bool Confirm(Library current,Library draft,bool always=true,bool replace=false)
    {
        var review=new ImportReview(current,draft);
        if(!always && !review.RequiresTrust)return true;
        var allow=Check("Доверяю источнику и разрешаю перенос выделенных параметров");
        var panel=new DockPanel();
        var hint=Header(replace?"Замена всего списка":"Изменения в списке");
        DockPanel.SetDock(hint,Dock.Top);
        panel.Children.Add(hint);
        if(review.RequiresTrust)
        {
            var note=Label("");
            void Describe()=>note.Text=allow.IsChecked==true?
                "Зелёные поля будут перенесены. Проверьте пути и параметры перед применением.":
                "Жёлтые поля не переносятся. Параметры запуска можно задать позже в F2.";
            allow.Checked+=(_,_)=>Describe();
            allow.Unchecked+=(_,_)=>Describe();
            Describe();
            var bottom=Stack(allow,note);
            DockPanel.SetDock(bottom,Dock.Bottom);
            panel.Children.Add(bottom);
        }
        panel.Children.Add(review.Table(allow));
        return Dialog("Проверка изменений",panel,()=>review.Apply(allow.IsChecked==true),"Применить",690,505);
    }
}
