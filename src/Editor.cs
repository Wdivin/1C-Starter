namespace Starter;

static class Editor
{
    public static bool Edit(Library list, Vault vault, Base b)
    {
        var name=Input(b.Name);
        var kind=Protection.Selector(b.Kind);
        var groups=Combo(list.Groups.Concat(list.Bases.Select(x=>x.Group)).Prepend(""),b.Group,true);
        var version=Combo(new[]{"8.3","8.5"}.Concat(Platform.Installed().Select(x=>x.Release.ToString())),b.Version,true);
        var bits=Combo(["Авто","x64","x86"],b.Bits);
        var exe=Combo(Platform.Installed().SelectMany(p=>new[]{p.Thick?p.PathTo(false):"",p.Thin?p.PathTo(true):""})
            .Prepend(""),b.Platform,true);
        exe.ToolTip="Можно выбрать клиент из общего списка или очистить поле для подбора по версии.";
        var mode=Combo(["Авто","Тонкий клиент","Толстый клиент","Толстый клиент (ОП)","Толстый клиент (УП)"],b.Client);
        var options=Input(b.Options);
        var epf=Input(b.Processing);
        var config=Input(b.Config);
        var release=Input(b.Release);
        var note=Input(b.Description);
        var folder=Input(b.Folder);
        var server=Input(b.Server);
        var catalog=Input(b.Catalog);
        var type=Combo(["Компьютер или локальная сеть","На сервере 1С:Предприятия"],b.Remote?"На сервере 1С:Предприятия":"Компьютер или локальная сеть");
        var local=Field("Каталог базы",folder,Browse(folder));
        var remote=Stack(Field("Кластер серверов",server),Field("Имя базы в кластере",catalog));
        void Toggle()
        {
            remote.Visibility=type.SelectedIndex==1 ? Visibility.Visible:Visibility.Collapsed;
            local.Visibility=type.SelectedIndex==0 ? Visibility.Visible:Visibility.Collapsed;
            bits.IsEnabled=version.IsEnabled=string.IsNullOrWhiteSpace(exe.Text);
        }
        type.SelectionChanged+=(_,_)=>Toggle();
        exe.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,new TextChangedEventHandler((_,_)=>exe.Dispatcher.InvokeAsync(Toggle)));
        exe.SelectionChanged+=(_,_)=>exe.Dispatcher.InvokeAsync(Toggle);
        Toggle();

        var windows=Check("Аутентификация Windows",b.WindowsAuth);
        var repo=Input(b.Repository);
        TextBox[] users=[Input(),Input(),Input()];
        PasswordBox[] pass=[new(),new(),new()];
        var auth=Stack(windows);
        if(b.PasswordsToEnter!=0)auth.Children.Add(Label("После переноса введите пароли: "+LegacyProfile.Roles(b.PasswordsToEnter)));
        string[] titles=["1С:Предприятие","Конфигуратор","Хранилище конфигурации"];
        for(int i=0;i<3;i++)
        {
            auth.Children.Add(Header(titles[i]));
            if (i==2) auth.Children.Add(Field("Путь к хранилищу",repo,Browse(repo)));
            auth.Children.Add(Field("Пользователь",users[i]));
            auth.Children.Add(Field("Пароль",pass[i]));
        }
        bool loaded=false;
        void LoadAuth()
        {
            if (loaded) return;
            if (b.Cipher!=null) Unlock(vault,list);
            var a=vault.Open(b);
            int i=0;
            foreach(var login in new[]{a.Enterprise,a.Designer,a.Repository})
            {
                users[i].Text=login.Name;
                pass[i++].Password=login.Password;
            }
            loaded=true;
        }
        var plans=new PlanEditor(b);
        var favorite=Check("В избранном",b.Favorite);
        var dbl=Combo(["1С:Предприятие","Конфигуратор"],b.OpenDesigner?"Конфигуратор":"1С:Предприятие");
        var pages = new FrameworkElement[]{
            Stack(Field("Назначение",kind),Header("Сведения о конфигурации"),Field("Конфигурация",config),Field("Релиз",release),Field("Комментарий",note),
                  Header("Используемая платформа"),Field("Версия платформы",version),Field("Разрядность",bits),
                  Field("Исполняемый файл",exe,Btn("…",()=>exe.Text=FileDialog("Клиенты 1С|1cv8.exe;1cv8c.exe")??exe.Text)),
                  Label("Если указан файл, он имеет приоритет над версией."),
                  Header("Параметры запуска"),Field("Режим",mode),
                  Field("Доп. параметры",options,Btn("…",()=>Parameters.Edit(options),"Конструктор параметров")),
                  Field("Внешняя обработка",epf,Browse(epf,"Обработки и отчёты|*.epf;*.erf"))),
            Stack(Header("Размещение информационной базы"),Field("Вариант",type),local,remote,
                Header("Идентификатор базы"),Label(b.Id.ToString())),
            auth,
            plans.View,
            Stack(Header("Прочие свойства"),Field("Группа",groups),Field("Двойной щелчок",dbl),favorite)
        };
        var nav=new ListBox{Width=182,ItemsSource=new[]{"1. Сведения","2. Подключение","3. Аутентификация","4. Резервное копирование","5. Прочие свойства"},Background=ColorOf("#F1F1F1"),BorderThickness=new Thickness(0)};
        var frame=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(10,0,6,10),Background=Brushes.White};
        nav.SelectionChanged+=(_,_)=>{
            if (nav.SelectedIndex==2 && !loaded)
            {
                try { LoadAuth(); }
                catch(Exception ex) { if(ex is not OperationCanceledException) Tell(ex.Message,true); nav.SelectedIndex=0; return; }
            }
            if(nav.SelectedIndex>=0) frame.Content=pages[nav.SelectedIndex];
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
            b.Folder=folder.Text.Trim(); b.Server=server.Text.Trim(); b.Catalog=catalog.Text.Trim(); b.Remote=type.SelectedIndex==1;
            if(b.Config!=config.Text || b.Release!=release.Text)b.InheritedConfiguration=false;
            b.Config=config.Text; b.Description=note.Text; b.Release=release.Text;
            b.Bits=bits.Text; b.Version=version.Text.Trim(); b.Platform=exe.Text.Trim(); b.Client=mode.Text;
            b.Options=options.Text.Trim(); b.Processing=epf.Text.Trim(); b.WindowsAuth=windows.IsChecked==true; b.Repository=repo.Text.Trim();
            plans.Apply(b);
            b.Favorite=favorite.IsChecked==true; b.OpenDesigner=dbl.SelectedIndex==1;
            b.Validate();
            if (b.Group.Contains("\\\\") || b.Group.Count(c=>c=='\\')>60) throw new InvalidDataException("Проверьте путь группы.");
            if (b.BackupDir=="") throw new InvalidDataException("Укажите каталог для копий.");
            if (loaded)
            {
                for(int i=0;i<3;i++)
                    if(users[i].Text=="" || pass[i].Password!="")b.PasswordsToEnter&=~(PasswordHint)(1<<i);
                Login Read(int i) => new(){Name=users[i].Text,Password=pass[i].Password};
                if (users.All(x=>x.Text=="") && pass.All(x=>x.Password=="")) b.Cipher=null;
                else
                {
                    for(int i=0;i<3;i++)
                        if (pass[i].Password!="" && users[i].Text=="") throw new InvalidDataException("Укажите пользователя для "+titles[i]);
                    Unlock(vault,list);
                    vault.Seal(b,new Accounts{Enterprise=Read(0),Designer=Read(1),Repository=Read(2)});
                }
            }
        },width:780,height:594);
    }
}
