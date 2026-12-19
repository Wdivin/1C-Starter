namespace Starter;

public partial class Main
{
    async Task CommonLists()
    {
        List<string> paths=[];
        await Work("Поиск общих списков…",async()=>paths=await Task.Run(()=>V8List.Common()));
        if(paths.Count==0){Tell("В настройках 1С не найдены общие списки CommonInfoBases.");return;}
        var files=new ListBox{ItemsSource=paths,SelectedIndex=0,Height=176};
        if(Dialog("Общие списки 1С",Stack(Label("Выберите список для чтения. Изменения применяются только в стартере."),files),
            ()=>{},"Сравнить",650))await ExchangeLists(false,(string)files.SelectedItem,true);
    }

    async Task ImportManager()
    {
        var old=Full(@"..\..\Original\SMSettings\"+Environment.UserName);
        var picker=new OpenFileDialog{Filter="StartManager 1.4 и 2.0|v8config.smc;settings.json;*.zip|Файлы настроек|*.smc;*.json;*.zip",
            Title="Выберите v8config.smc, settings.json или ZIP-снимок списка StartManager"};
        if(Directory.Exists(old))picker.InitialDirectory=old;
        if(picker.ShowDialog()!=true)return;
        var path=picker.FileName;
        string reference=Standard;
        if(!Path.GetExtension(path).Equals(".zip",StringComparison.OrdinalIgnoreCase))
        {
            var field=Input(Standard);
            if(!Dialog("Импорт из StartManager",Stack(Label(path),Header("Откуда взять адреса и группы"),
                Field("",field,Browse(field,"Списки 1С и снимки StartManager|*.v8i;*.v8sx")),
                Label("Выберите исходный .v8i или снимок .v8sx. Очистите путь для сопоставления по ID только с текущими базами."),
                Label("Пароли не переносятся. Уже заполненные логины и пароли сохраняются.")),()=>{},"Сравнить",610))return;
            reference=field.Text.Trim();
        }
        await ExchangeLists(false,reference,false,path);
    }

    async Task ExchangeLists(bool export,string? source=null,bool common=false,string? legacyFile=null)
    {
        var path=source??Standard;
        Exchange? exchange=null;
        await Work("Сравнение списков…",async()=>exchange=await Task.Run(()=>{
            var legacy=legacyFile==null?null:LegacyData.Read(legacyFile);
            if(export && (source!=null || common || legacy!=null || V8List.Common().Contains(Standard,StringComparer.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Общие и сторонние списки доступны только для чтения.");
            var file=legacy?.Embedded??(legacy!=null && (path=="" || (path==Standard && !File.Exists(path)))
                ?V8List.FromBytes([]):V8List.Open(path,export));
            bool shared=common || (!export && path!="" && path!=Standard && V8List.Common().Contains(path,StringComparer.OrdinalIgnoreCase));
            return new Exchange(list,file,export,shared,legacy);
        }));
        if(exchange==null)return;
        var direction=export?"Стартер → штатный список 1С":legacyFile!=null?"StartManager → Стартер":common?"Общий список → Стартер":"Список 1С → Стартер";
        var chosen=SelectChanges(exchange,direction,legacyFile??path,export,out bool logins);
        if(chosen==null)return;
        if(export)
        {
            if(!Ask($"Передать изменений в локальный список 1С: {chosen.Length}?\n{Standard}\nСуществующий файл будет сохранён в .bak рядом с оригиналом."))return;
            var backup=exchange.Export(chosen);
            Tell("Список 1С сохранён."+(backup==null?"":"\nПредыдущая версия:\n"+backup));
            return;
        }
        var launchChanges=chosen.Where(c=>c.Extra!=null && c.Item!=null).Select(c=>c.Item!).Where(b=>{
            var prior=list.Bases.FirstOrDefault(x=>x.Id==b.Id);
            return (b.Platform!="" && b.Platform!=prior?.Platform) || (b.Processing!="" && b.Processing!=prior?.Processing)
                || (b.Options!="" && b.Options!=prior?.Options);
        }).ToArray();
        if(launchChanges.Length>0)
        {
            var details=string.Join("\n\n",launchChanges.Select(b=>string.Join("\n",new[]{b.Name,b.Platform,b.Processing,b.Options}.Where(x=>x!=""))));
            var allow=Check("Перенести показанные пути EXE, обработки и ключи запуска");
            var review=new ScrollViewer{Content=Label(details),MaxHeight=240,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            if(!Dialog("Параметры запуска из StartManager",Stack(review,allow),()=>{},"Продолжить",620))return;
            if(allow.IsChecked!=true)
                foreach(var b in launchChanges)
                {
                    var prior=list.Bases.FirstOrDefault(x=>x.Id==b.Id);
                    b.Platform=prior?.Platform??"";
                    b.Processing=prior?.Processing??"";
                    b.Options=prior?.Options??"";
                }
        }
        Library? draft=null;
        bool created=false;
        try
        {
            draft=exchange.ImportInto(list,chosen,logins,vault,copy=>{
                created=copy.Check=="";
                Unlock(vault,copy);
            });
            if(!Protection.AllowChanges(list,draft))return;
            if(JsonSerializer.Serialize(list)==JsonSerializer.Serialize(draft)){Tell("Выбранные настройки уже есть в списке.");return;}
            Store.Save(draft,true);
            var previous=list;
            list=draft;
            closed.Clear();tab=0;Search.Clear();Branch.SelectedIndex=0;
            foreach(var change in chosen.Where(x=>x.Extra!=null))
            {
                var b=change.Item!;
                if(previous.Bases.FirstOrDefault(x=>x.Id==b.Id)?.Platform!=b.Platform && configs.Get(b)!=null)configs.Forget(b);
            }
            Refresh(chosen.FirstOrDefault(x=>x.Item!=null)?.Item?.Id);
            int reminders=list.Bases.Count(b=>b.PasswordsToEnter!=0 && chosen.Any(c=>c.Item?.Id==b.Id));
            Tell($"Изменений в стартере: {chosen.Length}. Предыдущий список сохранён в папке снимков."+
                (reminders==0?"":$"\nВвод паролей нужен для {reminders} баз. Откройте F2 → Аутентификация."));
        }
        finally {if(created && !ReferenceEquals(draft,list))vault.Dispose();}
    }

    internal static Change[]? SelectChanges(Exchange exchange,string title,string path,bool export,out bool logins)
    {
        logins=false;
        if(exchange.Rows.Count==0 && exchange.Notes.Count==0){Tell("Различий нет.");return null;}
        var filter=Input();
        var total=Header("");
        var checkLogins=Check("Перенести логины в зашифрованное хранилище",true);
        if(!exchange.Rows.Any(x=>x.Extra?.HasLogins==true))checkLogins.Visibility=Visibility.Collapsed;
        var panel=Stack();
        var entries=new List<(Change Change,CheckBox Choice,DockPanel Row)>();
        var detail=Input();
        detail.IsReadOnly=true;detail.TextWrapping=TextWrapping.Wrap;detail.Height=112;
        detail.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        var warnings=exchange.Notes.Distinct().ToList();
        void Summary()
        {
            total.Text=$"Отмечено: {entries.Count(x=>x.Choice.IsChecked==true)} из {entries.Count}    Конфликтов: {entries.Count(x=>!x.Change.Enabled)}";
        }
        foreach(var change in exchange.Rows)
        {
            bool recommended=!export && change.Kind is ExchangeKind.Add or ExchangeKind.Group;
            var box=Check(change.Title.Replace("_","__"),recommended && change.Extra==null);
            box.IsEnabled=change.Enabled;
            box.Click+=(_,_)=>Summary();
            var kind=Label(change.State);
            kind.Width=118;
            if(!change.Enabled || change.Kind==ExchangeKind.Profile)kind.Foreground=ColorOf("#A55016");
            var show=Btn("Сведения",()=>detail.Text=change.Details);
            DockPanel.SetDock(show,Dock.Right);
            var line=new DockPanel();
            line.Children.Add(show);line.Children.Add(kind);line.Children.Add(box);
            line.ToolTip=change.Details;
            line.PreviewMouseLeftButtonDown+=(_,_)=>detail.Text=change.Details;
            panel.Children.Add(line);
            entries.Add((change,box,line));
        }
        void Select(bool enabled)
        {
            foreach(var entry in entries.Where(x=>x.Row.IsVisible && x.Choice.IsEnabled))entry.Choice.IsChecked=enabled;
            Summary();
        }
        filter.TextChanged+=(_,_)=>{
            foreach(var (change,_,line) in entries)
                line.Visibility=(change.Title+" "+change.State+" "+change.Details).Contains(filter.Text.Trim(),StringComparison.CurrentCultureIgnoreCase)
                    ?Visibility.Visible:Visibility.Collapsed;
        };
        var hints=Btn($"Пропущено: {warnings.Count}",()=>detail.Text=string.Join("\n",warnings));
        if(warnings.Count==0)hints.Visibility=Visibility.Collapsed;
        Summary();
        detail.Text=exchange.Rows.FirstOrDefault()?.Details??string.Join("\n",warnings);
        var top=Stack(Label(path),Field("Поиск",filter,width:80),Row(Btn("Отметить видимые",()=>Select(true)),
            Btn("Снять отметки",()=>Select(false)),hints,total));
        var bottom=Stack(detail,checkLogins,Label(export?
            "В 1С передаются адреса, названия, группы, версии и клиенты. Логины, пароли и дополнительные ключи остаются в стартере.":
            "«Другой ID» добавляет отдельный профиль. Отсутствующие в источнике записи сохраняются."));
        var body=new DockPanel();
        DockPanel.SetDock(top,Dock.Top);DockPanel.SetDock(bottom,Dock.Bottom);
        body.Children.Add(top);body.Children.Add(bottom);
        body.Children.Add(new ScrollViewer{Content=panel,Background=Brushes.White,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        Change[] Selected()=>entries.Where(x=>x.Choice.IsChecked==true).Select(x=>x.Change).ToArray();
        if(!Dialog(title,body,()=>{
            if(Selected().Length==0)throw new InvalidOperationException("Отметьте записи для переноса.");
        },export?"Передать в 1С":"Применить",760,625))return null;
        logins=checkLogins.IsChecked==true;
        return Selected();
    }
}
