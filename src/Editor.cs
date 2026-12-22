namespace Starter;

static class Editor
{
    public static bool Edit(Library list, Vault vault, Base b)
    {
        var name=Input(b.Name);
        var kind=Protection.Selector(b.Kind);
        var groups=Combo(list.Groups.Concat(list.Bases.Select(x=>x.Group)).Prepend(""),b.Group,true);
        var bits=Combo(["Авто","x64","x86"],b.Bits);
        var version=new VersionPicker(b.Version,bits);
        string[] types=["Компьютер или локальная сеть","На сервере 1С:Предприятия","На веб-сервере"];
        var type=Combo(types,types[b.IsWeb?2:b.Remote?1:0]);
        bool IsWeb()=>type.SelectedIndex==2;
        bool webAuto=b.IsWeb && b.Client=="Авто";
        var exe=Combo([""],b.Platform,true);
        exe.Loaded+=(_,_)=>Guard(async()=>{
            var catalog=await PlatformCatalog.LoadAsync();
            if(!exe.IsLoaded)return;
            var typed=exe.Text;
            exe.ItemsSource=catalog.Clients.SelectMany(p=>new[]{!IsWeb() && p.Thick?p.PathTo(false):"",p.Thin?p.PathTo(true):""})
                .Prepend("").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            exe.Text=typed;
        });
        exe.ToolTip="Можно выбрать клиент из общего списка или очистить поле для подбора по версии.";
        var mode=Combo(["Авто","Тонкий клиент","Толстый клиент","Толстый клиент (ОП)","Толстый клиент (УП)"],b.Browser?"Авто":b.Client);
        var options=Input(b.Options);
        var epf=Input(b.Processing);
        var config=Input(b.Config);
        var release=Input(b.Release);
        var note=Input(b.Description);
        var folder=Input(b.Folder);
        var server=Input(b.Server);
        var catalog=Input(b.Catalog);
        var local=Field("Каталог базы",folder,Browse(folder));
        var remote=Stack(Field("Кластер серверов",server),Field("Имя базы в кластере",catalog));
        var url=Input(b.WebUrl??"");
        var preferred=Combo([WebPublication.Browser,WebPublication.Thin],b.IsWeb?b.ActionTitle(false):WebPublication.Browser);
        var result=Label("");
        result.Foreground=ColorOf("#385F7B");
        var probe=new Button{Content="Проверить"};
        using var cancel=new CancellationTokenSource();
        probe.Click+=(_,_)=>Guard(async()=>{
            var value=WebPublication.Parse(url.Text.Trim()).AbsoluteUri;
            probe.IsEnabled=false;
            result.Text="Проверка…";
            try
            {
                var status=await WebPublication.Check(value,cancel.Token);
                if(result.Text=="Проверка…")result.Text=status;
            }
            finally {probe.IsEnabled=true;}
        });
        url.TextChanged+=(_,_)=>result.Text="";
        var web=Stack(Field("Адрес публикации",url,probe),Field("Основной запуск",preferred),
            Label("Например, https://server/trade/. Укажите адрес без логина и пароля."),
            Label("Браузер использует собственный вход. Профили из раздела «Аутентификация» доступны тонкому клиенту."),result);
        preferred.SelectionChanged+=(_,_)=>webAuto=false;

        var auth=Stack();
        UserEditor? userEditor=null;
        void LoadAuth()
        {
            if(b.Cipher!=null) Unlock(vault,list);
            userEditor=new UserEditor(b,vault.Open(b));
            userEditor.SetWeb(IsWeb());
            auth.Children.Add(userEditor.View);
        }
        var plans=new PlanEditor(b);
        var favorite=Check("В избранном",b.Favorite);
        var dbl=Combo(["1С:Предприятие","Конфигуратор"],b.OpenDesigner?"Конфигуратор":"1С:Предприятие");
        var platformHeader=Header("Используемая платформа");
        var modeRow=Field("Режим",mode);
        var processingRow=Field("Внешняя обработка",epf,Browse(epf,"Обработки и отчёты|*.epf;*.erf"));
        var doubleClick=Field("Двойной щелчок",dbl);
        var pages = new FrameworkElement[]{
            Stack(Field("Назначение",kind),Header("Сведения о конфигурации"),Field("Конфигурация",config),Field("Релиз",release),Field("Комментарий",note),
                  platformHeader,Field("Версия платформы",version),Field("Разрядность",bits),
                  Field("Исполняемый файл",exe,Btn("…",()=>exe.Text=FileDialog(IsWeb()?"Тонкий клиент|1cv8c.exe":"Клиенты 1С|1cv8.exe;1cv8c.exe")??exe.Text)),
                  Label("Если указан файл, он имеет приоритет над версией."),
                  Header("Параметры запуска"),modeRow,
                  Field("Доп. параметры",options,Btn("…",()=>Parameters.Edit(options),"Конструктор параметров")),
                  processingRow),
            Stack(Header("Размещение информационной базы"),Field("Вариант",type),local,remote,web,
                Header("Идентификатор базы"),Label(b.Id.ToString())),
            auth,
            plans.View,
            Stack(Header("Прочие свойства"),Field("Группа",groups),doubleClick,favorite)
        };
        var nav=new ListBox{Width=182,ItemsSource=new[]{"1. Сведения","2. Подключение","3. Аутентификация","4. Резервное копирование","5. Прочие свойства"},Background=Brushes.Transparent,BorderThickness=new Thickness(0)};
        var frame=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(10,0,6,10),Background=Brushes.White};
        string[] help={"Платформы","Первые шаги","Пользователи","Резервное копирование","Список и группы"};
        void UpdateHelp()
        {
            if(nav.SelectedIndex>=0 && Window.GetWindow(nav) is {} window)
                window.Tag=help[nav.SelectedIndex];
        }
        void Toggle()
        {
            remote.Visibility=type.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;
            local.Visibility=type.SelectedIndex==0?Visibility.Visible:Visibility.Collapsed;
            web.Visibility=IsWeb()?Visibility.Visible:Visibility.Collapsed;
            modeRow.Visibility=processingRow.Visibility=doubleClick.Visibility=IsWeb()?Visibility.Collapsed:Visibility.Visible;
            platformHeader.Text=IsWeb()?"Платформа для тонкого клиента":"Используемая платформа";
            bits.IsEnabled=version.IsEnabled=string.IsNullOrWhiteSpace(exe.Text);
            if(nav.ItemContainerGenerator.ContainerFromIndex(3) is ListBoxItem item)item.IsEnabled=!IsWeb();
            help[1]=IsWeb()?"Веб-публикации":"Первые шаги";
            help[2]=IsWeb()?"Веб-публикации":"Пользователи";
            userEditor?.SetWeb(IsWeb());
            UpdateHelp();
        }
        type.SelectionChanged+=(_,_)=>Toggle();
        exe.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,new TextChangedEventHandler((_,_)=>exe.Dispatcher.InvokeAsync(Toggle)));
        exe.SelectionChanged+=(_,_)=>exe.Dispatcher.InvokeAsync(Toggle);
        nav.Loaded+=(_,_)=>{Window.GetWindow(nav).Closed+=(_,_)=>cancel.Cancel();Toggle();};
        Toggle();
        nav.SelectionChanged+=(_,_)=>{
            if (nav.SelectedIndex==2 && userEditor==null)
            {
                try { LoadAuth(); }
                catch(Exception ex) { if(ex is not OperationCanceledException) Tell(ex.Message,true); nav.SelectedIndex=0; return; }
            }
            if(nav.SelectedIndex>=0) frame.Content=pages[nav.SelectedIndex];
            UpdateHelp();
        };
        nav.SelectedIndex=0;
        var body=new DockPanel();
        var top=Field("Наименование",name,width:174);
        top.Margin=new Thickness(0,0,0,7);
        DockPanel.SetDock(top,Dock.Top);
        body.Children.Add(top); body.Children.Add(nav); body.Children.Add(frame);
        return Dialog("Свойства информационной базы",body,()=>{
            b.Kind=(BaseKind)kind.SelectedIndex;
            b.Name=name.Text.Trim(); b.Group=groups.Text.Trim().Replace('/','\\').Trim('\\');
            b.WebUrl=IsWeb()?WebPublication.Parse(url.Text.Trim()).AbsoluteUri:null;
            b.Folder=IsWeb()?"":folder.Text.Trim(); b.Server=IsWeb()?"":server.Text.Trim(); b.Catalog=IsWeb()?"":catalog.Text.Trim(); b.Remote=type.SelectedIndex==1;
            if(b.Config!=config.Text || b.Release!=release.Text)b.InheritedConfiguration=false;
            b.Config=config.Text; b.Description=note.Text; b.Release=release.Text;
            b.Bits=bits.Text; b.Version=version.Text.Trim(); b.Platform=exe.Text.Trim();
            if(IsWeb() && b.Platform!="" && !Path.GetFileName(b.Platform).Equals("1cv8c.exe",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("В «Сведениях» выберите 1cv8c.exe или очистите поле «Исполняемый файл».");
            b.Client=IsWeb()?(preferred.SelectedIndex==0?WebPublication.Browser:webAuto?"Авто":WebPublication.Thin):mode.Text;
            b.Options=options.Text.Trim(); b.Processing=epf.Text.Trim();
            if(!IsWeb())plans.Apply(b);
            b.Favorite=favorite.IsChecked==true; b.OpenDesigner=!IsWeb() && dbl.SelectedIndex==1;
            b.Validate();
            if (b.Group.Contains("\\\\") || b.Group.Count(c=>c=='\\')>60) throw new InvalidDataException("Проверьте путь группы.");
            if (b.BackupDir=="") throw new InvalidDataException("Укажите каталог для копий.");
            userEditor?.Apply(b,list,vault);
        },width:780,height:635);
    }
}
