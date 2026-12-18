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
        string? path=FileDialog("Список баз 1С|*.v8i",Path.GetDirectoryName(Standard)!);
        if (path!=null) Candidates(Import.Read(path),false);
    }
    async Task Scan()
    {
        var folder=FolderDialog("Искать 1Cv8.1CD в папке и её подпапках");
        if(folder==null) return;
        using var cancel=new CancellationTokenSource();
        var stop=Btn("Остановить",()=>cancel.Cancel());
        var progress=new Window{Owner=this,Title="Поиск файловых баз",Width=430,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Content=Stack(Label(folder),new ProgressBar{IsIndeterminate=true,Height=5,Margin=new Thickness(5)},stop)};
        progress.Closing+=(_,_)=>cancel.Cancel();
        int skipped=0;
        List<Base> found=[];
        progress.Show();
        try { await Work("Поиск баз…",async ()=>found=await Task.Run(()=>Import.Scan(folder,cancel.Token,out skipped))); }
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
        var options=Combo(["8.3","8.5"],Branch.SelectedIndex==2?"8.5":"8.3");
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
            Commit(x=>x.Bases.AddRange(chosen));
        },"Добавить",680,460)){tab=0;closed.Clear();Search.Clear();Branch.SelectedIndex=0;Refresh();}
    }
    void SaveCopy()
    {
        Directory.CreateDirectory(Snapshots);
        var d=new SaveFileDialog{Filter="Список стартера|*.json",InitialDirectory=Snapshots,FileName=Path.GetFileName(Store.Snapshot("Вручную"))};
        if(d.ShowDialog()==true)
        {
            Atomic(d.FileName,JsonSerializer.Serialize(list,Json));
            Status.Text="Сохранено: "+d.FileName;
        }
    }
    void RestoreList()
    {
        Directory.CreateDirectory(Snapshots);
        var file=FileDialog("Список стартера|*.json",Snapshots);
        if(file==null) return;
        var copy=Store.Read(file);
        if(!Ask($"Восстановить «{Path.GetFileName(file)}»?\nБаз: {copy.Bases.Count}, в избранном: {copy.Bases.Count(x=>x.Favorite)}.\nТекущий список будет сохранён отдельно. Данные баз не изменятся.")) return;
        Store.Save(copy,true);
        vault.Dispose();
        list=copy;
        closed.Clear();tab=0;Search.Clear();Branch.SelectedIndex=0;Refresh();
    }
    void Settings()
    {
        var auto=Check("Автосохранение списка перед изменениями (50 последних копий)",list.AutoSave);
        var source=Updates.Source;
        var mode=Combo(["GitHub","Папка","Отключено"],source switch {""=>"Отключено",Updates.GitHub=>"GitHub",_=>"Папка"});
        var folder=Input(source==Updates.GitHub?"":source);
        var path=Field("Папка выпусков",folder,Browse(folder));
        void Toggle()=>path.Visibility=mode.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;
        mode.SelectionChanged+=(_,_)=>Toggle();
        Toggle();
        Dialog("Настройки",Stack(Header("Список и избранное"),auto,Label("Рабочий список сохраняется всегда. Ручные копии не удаляются."),
            Header("Обновление стартера"),Field("Источник",mode),path,
            Label("Проверка при запуске, установка при выходе. Для обновлений из GitHub вход в аккаунт не требуется.")),
            ()=>{
                if(mode.SelectedIndex==1 && string.IsNullOrWhiteSpace(folder.Text))throw new InvalidDataException("Выберите папку выпусков.");
                Commit(x=>x.AutoSave=auto.IsChecked==true);
                Updates.Source=mode.SelectedIndex switch {0=>Updates.GitHub,1=>folder.Text.Trim(),_=>""};
            },width:570);
    }
    async Task Update(bool manual)
    {
        if(Updates.Source=="") {if(manual) Settings();return;}
        try
        {
            if(await Task.Run(Updates.Check))
                Status.Text="Обновление готово. Установка при выходе.";
            else if(manual) Tell("Установлена актуальная версия.");
        }
        catch(Exception ex){if(manual) Tell(ex.Message,true);else Status.Text="Обновление недоступно: "+ex.Message;}
    }
    void ClearCache()
    {
        var roaming=Check("Пользовательский кеш (Roaming)",true);
        var local=Check("Программный кеш (Local)",true);
        var protect=Check("Сохранить файлы профилей (.pfl)",true);
        var all=Check("Для всех баз в списке",Selected==null);
        all.IsEnabled=Selected!=null;
        Dialog("Очистка временных файлов",Stack(Header(Selected?.Name??"Все базы"),Label("Пользователь Windows — "+Environment.UserName),
            roaming,local,protect,all),()=>{
            if(!new[]{local,roaming}.Any(c=>c.IsChecked==true))throw new InvalidOperationException("Выберите вид кеша.");
            var paths=Cache.Targets(all.IsChecked==true?list.Bases:[Current],roaming.IsChecked==true,local.IsChecked==true);
            if(paths.Count==0){Tell("Каталогов кеша для выбранных идентификаторов нет.");return;}
            if(!Ask($"Закройте сеансы 1С. Очистить каталоги ({paths.Count})?\n\n"+string.Join("\n",paths.Take(6))+(paths.Count>6?"\n…":"")))throw new OperationCanceledException();
            foreach(var path in paths) Cache.Clear(path,protect.IsChecked==true);
            Tell($"Обработано каталогов: {paths.Count}.");
        },"Очистить",460);
    }
    async Task BackupDialog(bool restore)
    {
        var b=Clone(Current);
        string file;
        if(!restore)
        {
            var fmt=Combo(b.Remote?["DT","CF"]:["DT","CF","ZIP"],b.Remote && b.Format=="ZIP"?"DT":b.Format);
            var dir=Input(b.BackupDir);
            var prefix=Input(b.Prefix);
            if(!Dialog("Резервное копирование",Stack(Header(b.Name),Field("Сценарий",fmt),Field("Каталог назначения",dir,Browse(dir)),
                Field("Префикс",prefix),Label("DT — полная выгрузка. CF — только конфигурация. ZIP — файл закрытой базы. Перед выполнением завершите сеансы.")),()=>{
                if(dir.Text.Trim()=="") throw new InvalidDataException("Укажите каталог назначения.");
                b.Format=fmt.Text;b.BackupDir=dir.Text.Trim();b.Prefix=prefix.Text;
            },"Выполнить",550))return;
            file=Backup.Destination(b);
        }
        else
        {
            var input=FileDialog("Выгрузки и архивы|*.dt;*.cf;*.zip",Full(b.BackupDir));
            if(input==null)return;
            file=input;
            if(Path.GetExtension(file).Equals(".zip",StringComparison.OrdinalIgnoreCase))
            {
                var folder=FolderDialog("Выберите пустую папку для распаковки базы");
                if(folder==null)return;
                await Work("Распаковка архива…",()=>Task.Run(()=>Backup.Extract(file,folder)));
                var added=new Base{Folder=folder,Name=new DirectoryInfo(folder).Name,Version=b.Version,Group=b.Group};
                Candidates([added],false);
                return;
            }
            var typed=Input();
            bool cfg=Path.GetExtension(file).Equals(".cf",StringComparison.OrdinalIgnoreCase);
            if(!Dialog(cfg?"Загрузка конфигурации из CF":"Загрузка данных из DT",Stack(Header(cfg?"Основная конфигурация будет заменена без обновления БД":"Все данные выбранной базы будут заменены"),Label(b.Name+"\n"+b.Address+"\n\nФайл: "+file),
                Label("Сначала стартер создаст страховочную DT-копию. Для продолжения введите название базы."),typed),()=>{
                    if(typed.Text!=b.Name) throw new InvalidDataException("Название не совпадает.");
                },"Восстановить",550))return;
        }
        var accounts=!restore && b.Format=="ZIP"?new Accounts():Credentials(b);
        string? safety=null;
        await Work(restore?"Загрузка данных…":"Создание копии…",async ()=>{
            if(restore)
            {
                b.Format="DT";b.Prefix="Перед восстановлением";
                safety=Backup.Destination(b);
                await Backup.Run(b,accounts,safety,false);
            }
            await Backup.Run(b,accounts,file,restore);
        });
        Tell(restore?"Загрузка завершена. Страховочная копия:\n"+safety:"Копия создана:\n"+file);
    }
}
