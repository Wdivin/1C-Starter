namespace Starter;

public partial class Main
{
    async Task WithProgress(string title,Func<IProgress<BackupStep>,Task> operation,FrameworkElement? details=null)
    {
        var stage=Header(title);
        stage.TextWrapping=TextWrapping.Wrap;
        var bar=ProgressTrack();
        var time=Label("");
        var watch=Stopwatch.StartNew();
        var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        timer.Tick+=(_,_)=>time.Text="Прошло "+watch.Elapsed.ToString(@"hh\:mm\:ss");
        ExportWait? current=null;
        var stop=new Button{Content="Остановить выгрузку…",Visibility=Visibility.Collapsed};
        var progress=new Progress<BackupStep>(step=>{
            stage.Text=step.Title;
            bar.IsIndeterminate=step.Percent==null;
            bar.Value=step.Percent??0;
            current=step.Export;
            stop.Visibility=current?.Active==true?Visibility.Visible:Visibility.Collapsed;
        });
        var content=Stack(stage,bar);
        if(details!=null)content.Children.Add(details);
        var dialog=new DialogWindow(title,this,dismiss:false,guide:false,resize:false){
            Width=490,SizeToContent=SizeToContent.Height,Content=WithFooter(content,stop,time)};
        dialog.Closing+=(_,e)=>e.Cancel=busy;
        stop.Click+=(_,_)=>{
            var export=current;
            if(export?.Active!=true)return;
            if(Ask("Завершить процесс Конфигуратора, выполняющий выгрузку?\n\n"+
                "Неполный файл будет удалён. Предыдущие копии сохранятся. База может оставаться занятой ещё некоторое время.",
                "Остановить","Остановка выгрузки",true,dialog))
                export.RequestStop();
        };
        dialog.Show();
        timer.Start();
        try{await Work(title,()=>Task.Run(()=>operation(progress)));}
        catch(ExportCancelledException ex){Status.Text=ex.Message;throw;}
        finally {timer.Stop();dialog.Close();}
    }

    internal bool ConfigureBackup(Base draft)
    {
        var plans=new PlanEditor(draft);
        var body=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=Math.Min(555,SystemParameters.WorkArea.Height-140),
            Content=Stack(Header(draft.Name),plans.View,Label("Завершите сеансы 1С. Сценарии сохранятся в свойствах этой базы."))};
        return Dialog("Резервная копия",body,()=>plans.Apply(draft),"Сохранить и выполнить",615);
    }

    async Task BackupDialog(bool restore)
    {
        var b=Clone(Current);
        b.RequireDirect();
        CheckNotScheduled(b);
        if(checking.Contains(b.Id))throw new InvalidOperationException("Дождитесь завершения чтения конфигурации в карточке базы.");
        if(!restore)
        {
            if(!ConfigureBackup(b))return;
            var plan=BackupPlan.Active(b);
            var accounts=BackupPlan.IsArchive(plan.Format)?new Accounts():Credentials(b);
            editingBackup=true;
            try
            {
                Commit(x=>x.Bases[x.Bases.FindIndex(y=>y.Id==b.Id)]=b,b.Id);
                await ApplyScheduleEdits(b);
            }
            finally {editingBackup=false;}
            HistoryEntry? result=null;
            await WithProgress("Резервное копирование",async p=>result=await Backup.Save(b,accounts,plan,p));
            Tell($"Копия готова · {result!.Size}\n\n"+string.Join("\n",result.Files.Select(x=>Full(x.Path))));
            return;
        }
        var selected=ChooseBackup(b);
        if(selected==null)return;
        if(selected.NewBase)await CopyDialog(b,selected);
        else await ReplaceData(b,selected);
    }

    internal record Selection(string File,BackupFile? Record,bool NewBase)
    {
        public string Resolve(IProgress<BackupStep> progress)
        {
            if(Record==null)
            {
                if(!System.IO.File.Exists(File) || new FileInfo(File).Length==0)throw new IOException("Файл не найден или пуст.");
                return File;
            }
            progress.Report(new("Проверка SHA-256 выбранной копии"));
            return Backup.Verified(Record);
        }
    }

    internal Selection? ChooseBackup(Base b)
    {
        List<HistoryEntry> history;
        string? unavailable=null;
        try {history=Backup.History(b);}
        catch(BackupAttemptException ex)
        {
            history=[];
            unavailable=ex.Message+"\nЧерез «Из файла…» можно создать новую базу из DT или архива.";
        }
        var grid=new GridView{AllowsColumnReorder=false};
        foreach(var (label,property,width) in new[]{
            ("Дата и время","Date",155),("Сценарий","Label",178),("Вид","Format",53),
            ("Размер","Size",92),("Платформа","Platform",120),("Результат","Status",107)})
            grid.Columns.Add(new GridViewColumn{Header=label,Width=width,DisplayMemberBinding=new System.Windows.Data.Binding(property)});
        var items=new ListView{ItemsSource=history,View=grid,SelectionMode=SelectionMode.Single};
        var location=new ComboBox();
        var note=Label("");
        const string create="В новую файловую базу",replace="Заменить данные выбранной базы",cfg="Загрузить конфигурацию в выбранную базу";
        var action=new ComboBox();
        BackupFile[] records=[];
        string? external=null;
        void Pick(HistoryEntry? row)
        {
            records=row?.Files.ToArray()??[];
            location.ItemsSource=external==null?records.Select(x=>Full(x.Path)).ToArray():new[]{external};
            location.SelectedIndex=0;
            location.ToolTip=location.SelectedItem;
            string ext=Path.GetExtension(location.SelectedItem as string)?.ToLowerInvariant()??"";
            action.ItemsSource=ext switch {
                ".dt" when unavailable==null=>new[]{create,replace},
                ".cf" when unavailable==null=>new[]{cfg},
                ".dt" or ".zip" or ".7z" or ".rar"=>new[]{create},_=>Array.Empty<string>()};
            action.SelectedIndex=0;
            note.Text=unavailable??(row?.Error is {Length:>0}?row.Error:external!=null?"Выбран внешний файл.":history.Count==0?
                "История пуста. Для копий из предыдущих версий нажмите «Из файла…».":"Для восстановления можно выбрать любой из каталогов этой копии.");
        }
        items.SelectionChanged+=(_,_)=>{external=null;Pick(items.SelectedItem as HistoryEntry);};
        location.SelectionChanged+=(_,_)=>location.ToolTip=location.SelectedItem;
        var browse=Btn("Из файла…",()=>{
            var filter=unavailable==null?"Выгрузки и архивы 1С|*.dt;*.cf;*.zip;*.7z;*.rar":"Копия базы|*.dt;*.zip;*.7z;*.rar";
            var path=FileDialog(filter,Full(Backup.ActiveFolder(b)));
            if(path==null)return;
            items.SelectedIndex=-1;
            external=path;
            Pick(null);
        });
        if(history.Count>0)items.SelectedIndex=0;else Pick(null);
        var footer=Stack(Field("Файл",location,browse,90),Field("Восстановить",action,width:90),
            new ScrollViewer{MaxHeight=72,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=note});
        var header=Header(b.Name+"    ·    "+history.Count+" записей");
        var body=new DockPanel();
        DockPanel.SetDock(header,Dock.Top);
        DockPanel.SetDock(footer,Dock.Bottom);
        body.Children.Add(header);body.Children.Add(footer);body.Children.Add(items);
        Button? repair=null;
        if(unavailable!=null && ProfileRecovery.CanRestoreHistory(b))
        {
            repair=Btn("Вернуть историю…",()=>{
                CheckNotScheduled(b);
                if(!Ask("Восстановить историю из последней локальной копии? Исходный файл будет сохранён с расширением .damaged. Данные базы и архивы останутся на месте.",
                    "Вернуть историю","Восстановление истории"))return;
                var damaged=ProfileRecovery.RestoreHistory(b);
                history=Backup.History(b);
                unavailable=null;
                external=null;
                items.ItemsSource=history;
                header.Text=b.Name+"    ·    "+history.Count+" записей";
                if(history.Count>0)items.SelectedIndex=0;else Pick(null);
                repair!.Visibility=Visibility.Collapsed;
                Tell("История восстановлена. Прежний файл:\n"+damaged);
            });
        }
        Selection? result=null;
        if(!Dialog("История и восстановление",body,()=>{
            if(location.SelectedItem is not string path || action.SelectedIndex<0)throw new InvalidOperationException("Выберите копию или откройте файл.");
            Backup.CheckInputName(path);
            result=new(path,external==null?records[location.SelectedIndex]:null,action.SelectedItem as string==create);
        },"Далее",795,490,extra:repair))return null;
        return result;
    }

    async Task ReplaceData(Base b,Selection selected)
    {
        var typed=Input();
        bool cfg=Path.GetExtension(selected.File).Equals(".cf",StringComparison.OrdinalIgnoreCase);
        if(!Protection.Allow(list,b,cfg?"Загрузить конфигурацию из CF":"Заменить данные из DT"))return;
        if(!Dialog(cfg?"Загрузка конфигурации из CF":"Загрузка данных из DT",
            Stack(Header(cfg?"Основная конфигурация будет заменена без обновления БД":"Все данные выбранной базы будут заменены"),
            Label(b.Name+"\n"+b.Address+"\n\nФайл: "+selected.File),
            Label("Сначала стартер создаст страховочную DT-копию. Для продолжения введите название базы."),typed),()=>{
                if(typed.Text!=b.Name)throw new InvalidDataException("Название не совпадает.");
            },"Восстановить",550))return;
        var accounts=Credentials(b);
        string safety="";
        await WithProgress("Восстановление базы",async p=>{
            var path=selected.Resolve(p);
            var protection=await Backup.Save(b,accounts,Backup.Special(b,"Перед восстановлением"),p,"Страховочная");
            safety=Backup.Verified(protection.Files[0]);
            if(selected.Record!=null)Backup.Verified(selected.Record);
            p.Report(new("Загрузка "+Path.GetFileName(path)));
            await Backup.Run(b,accounts,path,true);
        });
        configs.Forget(b);
        Refresh(b.Id);
        Tell("Загрузка завершена. Страховочная копия:\n"+safety);
    }

    internal Base? CopySettings(Base b,Selection? selected)
    {
        var name=Input(b.Name+" — копия");
        var kind=Protection.Selector(BaseKind.Test);
        var groups=Combo(list.Groups.Concat(list.Bases.Select(x=>x.Group)).Prepend("").Prepend("Копии"),"Копии",true);
        string leaf="Copy_"+DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var folder=Input(Path.Combine("Copies",leaf));
        var choose=Btn("…",()=>{
            var parent=FolderDialog("Где создать новую папку базы?");
            if(parent!=null)folder.Text=Path.Combine(parent,leaf);
        });
        Base? result=null;
        if(!Dialog("Создать копию базы",Stack(Header(b.Name),
            Label(selected==null?"Закройте сеансы. Стартер выгрузит базу в DT и загрузит её в новую файловую базу. Выгрузка останется в истории.":selected.File),
            Field("Название копии",name),Field("Назначение",kind),Field("Новая папка",folder,choose),Field("Группа",groups),
            Label("Копия получит отдельную запись в списке. Пароли стартера, обработка и параметры запуска не переносятся.")),()=>{
                var copy=result!;
                if(configs.Get(b)?.Info is {} verified)
                {
                    copy.Config=verified.Name;
                    copy.Release=verified.Version;
                }
                copy.Kind=(BaseKind)kind.SelectedIndex;
                if(list.Bases.Any(x=>x.Key.Equals(copy.Key,StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("Этот каталог уже зарегистрирован.");
            },"Создать",620,validateAsync:async()=>{
                var (title,destination,group)=(name.Text,folder.Text,groups.Text);
                result=await PathProbe.Files.Read(()=>Backup.NewBase(b,title,destination,group));
            }))return null;
        return result;
    }
    async Task CopyDialog(Base b,Selection? selected)
    {
        b.RequireDirect();
        CheckNotScheduled(b);
        if(checking.Contains(b.Id))throw new InvalidOperationException("Дождитесь завершения чтения конфигурации в карточке базы.");
        var copy=CopySettings(b,selected);
        if(copy==null)return;
        var accounts=selected==null?Credentials(b):new Accounts();
        await WithProgress("Создание копии базы",p=>Backup.CreateCopy(b,accounts,copy,selected?.Resolve(p),p));
        try { Commit(x=>{x.Bases.Add(copy);TreeLayout.Reveal(x,copy.Group);},copy.Id); }
        catch(Exception ex){throw new IOException("Копия создана в "+Full(copy.Folder)+", но не добавлена в список.\n"+ex.Message,ex);}
        tab=0;Search.Clear();Branch.SelectedIndex=0;Refresh(copy.Id);
        Status.Text="Копия добавлена: "+copy.Name;
        Bases.Focus();
    }
}
