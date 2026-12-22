namespace Starter;

public partial class Main
{
    async Task Work(string text,Func<Task> action)
    {
        if (busy) return;
        busy=true;
        IsEnabled=false;
        Status.Text=text;
        try { await action(); }
        finally { busy=false;IsEnabled=true;ShowAddress(); }
    }
    void ImportFile()
    {
        string? path=FileDialog("Списки 1С и снимки StartManager|*.v8i;*.v8sx",Path.GetDirectoryName(Standard)!);
        if (path!=null) Guard(()=>ExchangeLists(false,path));
    }
    async Task Scan()
    {
        var folder=FolderDialog("Искать 1Cv8.1CD в папке и её подпапках");
        if(folder==null) return;
        using var cancel=new CancellationTokenSource();
        var stop=Btn("Остановить",()=>cancel.Cancel());
        var progress=new DialogWindow("Поиск файловых баз",this,guide:false,resize:false){
            Width=460,SizeToContent=SizeToContent.Height,
            Content=WithFooter(Stack(Label(folder),ProgressTrack()),stop)};
        progress.Closing+=(_,_)=>cancel.Cancel();
        int skipped=0;
        List<Base> found=[];
        progress.Show();
        var token=cancel.Token;
        try { await Work("Поиск баз…",async ()=>found=await Task.Run(()=>Import.Scan(folder,token,out skipped),token).WaitAsync(token)); }
        catch (OperationCanceledException) { return; }
        finally { if(progress.IsVisible) progress.Close(); }
        Candidates(found,true,skipped);
    }
    void Candidates(IEnumerable<Base> input,bool scanned,int skipped=0)
    {
        var missing=Import.Missing(list,input);
        string note=skipped>0?$" Пропущено недоступных папок: {skipped}.":"";
        if(missing.Count==0){Tell("Новых баз 8.3 или 8.5 не найдено."+note);return;}
        var checks=missing.Select(x=>Check($"{x.Name}    ·    {x.Address}",!scanned)).ToArray();
        var options=new VersionPicker(Branch.SelectedIndex==2?"8.5":"8.3");
        var group=Combo(list.Groups.Concat(list.Bases.Select(x=>x.Group)).Append(Group).Prepend(""),Group,true);
        var panel=new DockPanel();
        var all=Check($"Выбрать все ({checks.Length})"+note,!scanned);
        all.Click+=(_,_)=>{foreach(var box in checks)box.IsChecked=all.IsChecked;};
        var top=Stack(all);
        if(scanned){top.Children.Add(Field("Версия платформы",options));top.Children.Add(Field("Группа",group));}
        DockPanel.SetDock(top,Dock.Top);panel.Children.Add(top);
        panel.Children.Add(new ScrollViewer{Background=Brushes.White,Content=Stack(checks),HorizontalScrollBarVisibility=ScrollBarVisibility.Auto});
        if(Dialog("Добавление незарегистрированных баз",panel,()=>{
            var chosen=missing.Where((_,i)=>checks[i].IsChecked==true).ToList();
            if(chosen.Count==0) throw new InvalidOperationException("Отметьте базы для добавления.");
            if(scanned) foreach(var b in chosen){b.Version=options.Text;b.Group=group.Text.Trim('\\');}
            Commit(x=>{
                x.Bases.AddRange(chosen);
                foreach(var path in chosen.Select(b=>b.Group).Distinct())TreeLayout.Reveal(x,path);
            });
        },"Добавить",680,460)){tab=0;Search.Clear();Branch.SelectedIndex=0;Refresh();}
    }
    void SaveCopy()
    {
        Directory.CreateDirectory(Snapshots);
        var d=new SaveFileDialog{Title="Сохранить снимок списка баз",Filter="Список стартера|*.json",InitialDirectory=Snapshots,FileName=Path.GetFileName(Store.Snapshot("Вручную"))};
        if(Pick(d))
        {
            Atomic(d.FileName,JsonSerializer.Serialize(list,Json));
            Status.Text="Сохранено: "+d.FileName;
        }
    }
    internal static void ArchiverSettings()
    {
        var paths=ArchivePaths.Read();
        var seven=Input(paths.SevenZip);
        var rar=Input(paths.Rar);
        var status=Label("");
        int revision=0;
        void Explain()=>Guard(async()=>{
            int current=++revision;
            status.Text="Поиск архиваторов…";
            await Task.Delay(220);
            if(current!=revision || !status.IsLoaded)return;
            var tools=new ArchivePaths(seven.Text.Trim(),rar.Text.Trim());
            string Name(string format,bool read=false)
            {
                try{return tools.Resolve(format,read).Exe;}
                catch(FileNotFoundException){return "Не найден";}
            }
            string found;
            try {found=await PathProbe.Files.Read(()=>$"7z — {Name("7z")}\nСоздание RAR — {Name("RAR")}\nЧтение RAR — {Name("RAR",true)}");}
            catch(TimeoutException e){found=e.Message;}
            if(current==revision && status.IsLoaded)status.Text=found;
        });
        seven.TextChanged+=(_,_)=>Explain();
        rar.TextChanged+=(_,_)=>Explain();
        Explain();
        Dialog("Архиваторы",Stack(Label("Оставьте путь пустым для автоматического поиска. Можно указать путь относительно папки стартера."),
            Field("7-Zip",seven,Browse(seven,"Консольный 7-Zip|7z.exe;7za.exe"),115),
            Field("RAR",rar,Browse(rar,"Консольный RAR|Rar.exe"),115),
            Header("Обнаруженные утилиты"),status),
            ()=>new ArchivePaths(seven.Text.Trim(),rar.Text.Trim()).SaveValidated(),width:600,validateAsync:()=>{
                var values=new ArchivePaths(seven.Text.Trim(),rar.Text.Trim());
                return PathProbe.Files.Read(()=>{values.Validate();return true;});
            });
    }
    void Settings()
    {
        var shortcut=LogonShortcut.Current();
        var logon=Check("Запускать при входе в Windows");
        try {logon.IsChecked=shortcut.Enabled;}
        catch(Exception ex) when(ex is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException)
        {
            logon.IsEnabled=false;
            logon.Content="Автозапуск недоступен";
            logon.ToolTip=ex.Message;
        }
        bool registered=logon.IsChecked==true;
        var start=new ComboBox{ItemsSource=new[]{"Обычное окно","Развёрнутое окно","В трей только при входе в Windows"},SelectedIndex=(int)Startup.Mode};
        start.ToolTip="При ручном запуске окно всегда открывается на экране.";
        var auto=Check("Автосохранение списка перед изменениями (50 последних копий)",list.AutoSave);
        var minimize=Check("При сворачивании убирать окно в трей",minimizeToTray);
        minimize.ToolTip="Крестик и Alt+F4 всегда убирают окно в трей. Для завершения работы нажмите «Выход».";
        var afterLaunch=Check("Сворачивать после запуска базы",minimizeAfterLaunch);
        afterLaunch.ToolTip="Действует при запуске Предприятия и Конфигуратора. Место сворачивания задаётся флажком выше.";
        var source=Updates.Source;
        string[] choices=["GitHub · стабильные версии","GitHub · тестовые версии","Папка","Отключено"];
        var mode=Combo(choices,choices[source switch {Updates.GitHub=>0,Updates.Preview=>1,""=>3,_=>2}]);
        var folder=Input(Updates.Online(source)?"":source);
        var path=Field("Папка выпусков",folder,Browse(folder));
        var hint=Label("");
        void Toggle()
        {
            path.Visibility=mode.SelectedIndex==2?Visibility.Visible:Visibility.Collapsed;
            hint.Text=mode.SelectedIndex switch {
                0=>"Только стабильные выпуски. Вход в GitHub не требуется.",
                1=>"Включает предварительные выпуски (RC). Для проверки используйте отдельную копию стартера.",
                2=>"Укажите каталог со Starter.exe и подписанным release.json.",
                _=>"Проверка обновлений отключена."
            };
        }
        mode.SelectionChanged+=(_,_)=>Toggle();
        Toggle();
        var import=new Button{HorizontalAlignment=HorizontalAlignment.Left,ToolTip="Настройки StartManager из v8config.smc, settings.json или ZIP"};
        import.Content=Row(MenuArt.Icon("Импорт из StartManager…")!,Label("Импорт из StartManager…"));
        import.Padding=new Thickness(7,1,4,1);
        import.Click+=(_,_)=>Guard(async()=>{
            var window=Window.GetWindow(import);
            var content=(FrameworkElement)window.Content;
            void WaitForImport(object? sender,System.ComponentModel.CancelEventArgs e)=>e.Cancel=true;
            window.Closing+=WaitForImport;
            content.IsEnabled=false;
            try {await ImportManager();}
            finally {content.IsEnabled=true;window.Closing-=WaitForImport;import.Focus();}
        });
        Dialog("Настройки",Stack(Header("Запуск и окно"),Field("При запуске",start),logon,minimize,afterLaunch,
            Header("Список и избранное"),auto,Label("Рабочий список сохраняется всегда. Ручные копии не удаляются."),import,
            Header("Обновление стартера"),Field("Источник",mode),path,hint),
            ()=>{
                if(mode.SelectedIndex==2 && (string.IsNullOrWhiteSpace(folder.Text) || Updates.Online(folder.Text.Trim())))
                    throw new InvalidDataException("Выберите папку выпусков.");
                Commit(x=>x.AutoSave=auto.IsChecked==true);
                Atomic(TraySetting,minimize.IsChecked==true?"on":"off");
                minimizeToTray=minimize.IsChecked==true;
                Atomic(MinimizeAfterLaunchSetting,afterLaunch.IsChecked==true?"on":"off");
                minimizeAfterLaunch=afterLaunch.IsChecked==true;
                var newSource=mode.SelectedIndex switch {0=>Updates.GitHub,1=>Updates.Preview,2=>folder.Text.Trim(),_=>""};
                if(newSource!=Updates.Source)CancelDownload();
                Updates.Source=newSource;
                ShowUpdate(Updates.ReadyVersion);
                Startup.Mode=(StartMode)start.SelectedIndex;
                if(logon.IsEnabled && registered!=(logon.IsChecked==true))shortcut.Set(logon.IsChecked==true);
            },width:570,extra:Btn("Архиваторы…",ArchiverSettings));
    }
    internal bool RestartAfterUpdate {get;private set;}
    internal void ShowUpdate(Version? version)
    {
        UpdateReady.Visibility=version==null?Visibility.Collapsed:Visibility.Visible;
        if(version==null)return;
        var label=Label("Обновить до "+Updates.Display(version)+" и перезапустить");
        label.Margin=new Thickness(6,0,0,0);
        UpdateReady.Content=Row(MenuArt.Icon("Проверить обновления…")!,label);
    }
    void RestartForUpdate()
    {
        if(Updates.ReadyVersion is not {} version)return;
        if(busy || scheduledKey!=null || checking.Count!=0 || preparing)
        {Tell("Дождитесь завершения текущей операции.");return;}
        if(!Ask($"Установить версию {Updates.Display(version)} и снова открыть стартер?\n\nЗапущенные сеансы 1С останутся открыты. Если отложить перезапуск, обновление установится при выходе.",
            "Перезапустить","Обновление стартера",owner:this))return;
        if(Updates.ReadyVersion!=version)return;
        if(checking.Count!=0){Tell("Дождитесь завершения проверки конфигурации.");return;}
        RestartAfterUpdate=true;
        try {ExitApplication();}
        finally {if(sessionRunning)RestartAfterUpdate=false;}
    }
    CancellationTokenSource? downloadStop;
    Task<bool>? downloadWorker;

    void CancelDownload()
    {
        if(downloadStop==null)return;
        UpdateActivity.IsEnabled=false;
        DownloadLabel.Text="Отмена…";
        downloadStop.Cancel();
    }

    internal void FinishDownload()
    {
        // The UI dispatcher has stopped. Give the worker time to remove its temporary file.
        try {downloadWorker?.Wait(TimeSpan.FromSeconds(3));}
        catch(AggregateException){ /* Incomplete transfers cannot be installed. */ }
    }

    void DisplayTransfer(string caption)
    {
        UpdateReady.Visibility=Visibility.Collapsed;
        DownloadLabel.Text=caption;
        UpdateActivity.Visibility=Visibility.Visible;
    }

    async Task Update(bool manual)
    {
        if(Updates.Source=="") {if(manual) Settings();return;}
        await RunUpdate(manual,(token,progress)=>Updates.Check(Updates.Current,token,progress));
    }

    internal async Task RunUpdate(bool manual,Func<CancellationToken,IProgress<DownloadProgress>,bool> check)
    {
        if(downloadStop!=null)
        {
            if(manual && UpdateActivity.Visibility!=Visibility.Visible)DisplayTransfer("Проверка обновлений…");
            return;
        }
        var source=Updates.Source;
        if(manual && Status.Text=="Загрузка обновления отменена.")ShowAddress();
        using var stop=new CancellationTokenSource();
        downloadStop=stop;
        UpdateActivity.IsEnabled=true;
        if(manual && Updates.ReadyVersion==null)DisplayTransfer("Проверка обновлений…");
        var progress=new Progress<DownloadProgress>(p=>{
            if(downloadStop!=stop || stop.IsCancellationRequested || !sessionRunning)return;
            DisplayTransfer(p.Caption);
        });
        string? message=null;
        bool failed=false;
        try
        {
            downloadWorker=Task.Run(()=>check(stop.Token,progress),stop.Token);
            bool available=await downloadWorker;
            if(!available && manual)message="В выбранном источнике нет более новой версии.";
        }
        catch(OperationCanceledException) when(stop.IsCancellationRequested){}
        catch(Exception ex){failed=true;message="Обновление недоступно. "+ex.Message;}
        finally
        {
            downloadWorker=null;
            downloadStop=null;
            UpdateActivity.Visibility=Visibility.Collapsed;
            ShowUpdate(Updates.ReadyVersion);
        }
        if(!sessionRunning || source!=Updates.Source)return;
        if(stop.IsCancellationRequested){Status.Text="Загрузка обновления отменена.";return;}
        if(message==null)return;
        if(manual)Tell(message,failed);
        else Status.Text=message;
    }
}
