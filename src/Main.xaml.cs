namespace Starter;
record Entry(Base? Item,string Group,int Depth,bool Closed=false,BaseKind Kind=BaseKind.Unspecified,ConfigInfo? Verified=null,bool StarredSection=false)
{
    public bool StarHeader=>StarredSection && Item==null;
    public string RowKey=>Item!=null?(StarredSection?"F:":"B:")+Item.Id:StarHeader?"Favorites":"G:"+Group;
    public string Parent=>Item!=null?Group:TreeLayout.Parent(Group);
    public Visibility ArrowVisibility=>Item==null?Visibility.Visible:Visibility.Collapsed;
    public FileDetails Stats { get; init; }=new(Item);
    public string? Mark=>Kind switch
    {
        BaseKind.Production=>"M8,0 L15,3 V7 C15,11 12,14 8,16 C4,14 1,11 1,7 V3 Z M7,4 H9 V9 H7 Z M7,10 H9 V12 H7 Z",
        BaseKind.Test=>"M5,1 H11 V3 H10 V6 L15,14 Q15,16 13,16 H3 Q1,16 1,14 L6,6 V3 H5 Z M7,3 V7 L5,10 H11 L9,7 V3 Z",
        _=>null
    };
    public Brush MarkInk=>Kind==BaseKind.Production?ColorOf("#965313"):ColorOf("#236C88");
    public string Name => Item?.Name ?? (StarHeader?"Избранное":Group.Split('\\').Last());
    public string Version => Item?.Version??"";
    public string Config => Verified?.Name??Item?.Config??"";
    public string Release => Verified?.Version??Item?.Release??"";
    public string Note => Item?.Description??"";
    public string Address => Item?.Address??"";
    public string Hint => Item==null ? StarHeader?"Избранные базы":Group : string.Join("\n",new[]{Name,IconTitle,Kind==BaseKind.Unspecified?"":Kind.Title()+" база","1С "+Version,
        (Config+" "+Release).Trim(),Address,Note}.Where(s=>s.Length!=0));
    public string IconTitle=>StarHeader?"Избранное":Item?.IconTitle??"Группа";
    public DrawingImage? Icon=>MenuArt.Source(IconTitle);
    public DrawingImage? Star=>Item?.Favorite==true?MenuArt.Source("Избранное"):null;
    public Brush Ink => ColorOf(Item?.Favorite==true ? "#B53A23" : "#202124");
    public FontWeight Weight => Item?.Favorite==true || StarHeader?FontWeights.Bold:Item==null ? FontWeights.SemiBold:FontWeights.Normal;
    public Thickness Indent => new(Depth*16+3,0,0,0);
}

public partial class Main : Window
{
    Library list;
    readonly Vault vault=new();
    int tab;
    bool busy;
    internal Window? BlockingDialog=>OwnedWindows.OfType<Window>().LastOrDefault(w=>
        w.IsVisible && w is not (GuideWindow or AboutWindow));
    Base? Selected => Multiple?null:(Bases.SelectedItem as Entry)?.Item;
    string Group => Multiple?"":(Bases.SelectedItem as Entry)?.Group??"";
    Base Current => Selected ?? throw new InvalidOperationException("Выберите информационную базу.");
    public Main(Library library)
    {
        list=library;
        InitializeComponent();
        InitColumns();
        InitMoving();
        Title="Стартер 1С   •   "+Updates.Display(Updates.Current);
        BuildMenus();
        InitTray();
        UpdateReady.Click+=(_,_)=>Run(RestartForUpdate);
        UpdateActivity.Click+=(_,_)=>CancelDownload();
        Search.TextChanged+=(_,_)=>Refresh();
        Branch.SelectionChanged+=(_,_)=>Refresh();
        Reset.Click+=(_,_)=>Search.Clear();
        Bases.MouseDoubleClick+=(_,e)=>{if (!Multiple && Keyboard.Modifiers==ModifierKeys.None && AtRow(e)!=null && !IsArrow(e)) Run(Open);};
        Bases.PreviewMouseRightButtonDown+=(_,e)=>{
            if(AtRow(e) is ListViewItem row && !row.IsSelected)Bases.SelectedItem=row.Content;
        };
        PreviewKeyDown+=(_,e)=>Run(()=>Shortcut(e));
        Loaded+=(_,_)=>{BeginSession();Bases.Focus();};
        Closed+=(_,_)=>{
            sessionRunning=false;
            if(downloadWorker?.IsCompleted==false)downloadStop?.Cancel();
        };
        InitChecks();
        InitSchedules();
    }
    bool sessionRunning;
    internal bool SkipInitialUpdate { get; init; }
    event Action? SessionStarted;

    internal void OpenAtStartup(StartMode mode)
    {
        if(mode==StartMode.Tray)
        {
            EnsureTray();
            BeginSession();
            return;
        }
        if(mode==StartMode.Maximized)WindowState=previousState=WindowState.Maximized;
        Show();
    }

    void BeginSession()
    {
        if(sessionRunning)return;
        sessionRunning=true;
        Refresh();
        _=PlatformCatalog.LoadAsync();
        if(!SkipInitialUpdate)Guard(()=>Update(false));
        SessionStarted?.Invoke();
    }
    ListViewItem? AtRow(MouseButtonEventArgs e) => ItemsControl.ContainerFromElement(Bases,(DependencyObject)e.OriginalSource) as ListViewItem;
    void ShowAddress()
    {
        RefreshCommands?.Invoke();
        if(Multiple)
        {
            Location.Text=$"Выбрано баз: {Picked().Length}";
            Location.ToolTip=null;
            Status.Text="Правая кнопка — действия с выбранными базами   •   Esc — снять выделение";
            return;
        }
        Location.Text=Selected?.Address??Group;
        Location.ToolTip=Location.Text;
        string role=Bases.SelectedItem is Entry row && row.Kind!=BaseKind.Unspecified?row.Kind.Title()+"   •   ":"";
        Status.Text=Selected is {} b ? role+(b.PasswordsToEnter==0?"":"Введите пароли: "+LegacyProfile.Roles(b.PasswordsToEnter)+"   •   ")+
            (b.IsWeb?$"Веб-публикация   •   {b.ActionTitle(false)}":$"{(b.Remote?"Серверная":"Файловая")}   •   {b.Client}   •   {b.Bits}")+"   "+b.Description : "Готово";
    }
    void Refresh(Guid? select=null,string? key=null,bool pin=false)
    {
        var old=Bases.SelectedItem as Entry;
        key??=select==null || old?.Item?.Id==select?old?.RowKey:null;
        var scroll=pin?ListScroll():null;
        var offset=scroll?.VerticalOffset??0;
        var oldIndex=Bases.SelectedIndex;
        var picked=select==null && Multiple?Picked().Select(b=>b.Id).ToArray():[];
        var pickedRows=Bases.SelectedItems.OfType<Entry>().Select(x=>x.RowKey).ToHashSet();
        select??=Selected?.Id;
        var input=list.Bases.AsEnumerable();
        if (tab==1) input=input.Where(x=>x.Favorite);
        if (tab==2) input=input.Where(x=>x.LastUsed!=null).OrderByDescending(x=>x.LastUsed);
        if (Branch.SelectedIndex>0) input=input.Where(x=>x.Version.StartsWith(Branch.SelectedIndex==2 ? "8.5":"8.3"));
        string term=Search.Text.Trim();
        var items=input.Where(x=>term=="" || string.Join(" ",x.Name,x.Group,x.Description,x.Address,x.Config,x.Release,x.Version,
            configs.Get(x)?.Info?.Name,configs.Get(x)?.Info?.Version).Contains(term,StringComparison.CurrentCultureIgnoreCase)).ToList();
        var rows=new List<Entry>();
        var protectedKeys=Protection.ProtectedKeys(list);
        if(tab==0 && term=="")
        {
            var tree=new TreeLayout(list,items,Branch.SelectedIndex==0);
            var favoriteStats=new Dictionary<Guid,FileDetails>();
            var closed=list.CollapsedGroups.ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool favoritesClosed=list.FavoritesCollapsed;
            Entry Decorate(Entry row,int depth)=>row.Item is {} b?
                row with {Depth=depth,Kind=b.Effective(protectedKeys),Verified=configs.Get(b)?.Info,
                    Stats=favoriteStats.GetValueOrDefault(b.Id)??row.Stats}:
                row with {Depth=depth,Closed=row.StarHeader?favoritesClosed:closed.Contains(row.Group)};
            var favorites=tree.Children("",true);
            if(favorites.Count>0)
            {
                rows.Add(new(null,"",0,favoritesClosed,StarredSection:true));
                if(!favoritesClosed)foreach(var favorite in favorites)
                {
                    favoriteStats[favorite.Item!.Id]=favorite.Stats;
                    rows.Add(Decorate(favorite,1));
                }
            }
            void Tree(string path,int depth)
            {
                if(depth>64) return;
                foreach(var child in tree.Children(path))
                {
                    var row=Decorate(child,depth);
                    rows.Add(row);
                    if(row.Item==null && !row.Closed)Tree(row.Group,depth+1);
                }
            }
            Tree("",0);
        }
        else
        {
            if(tab==1)items=new TreeLayout(list,items,false).Children("",true).Select(e=>e.Item!).ToList();
            rows.AddRange(items.Select(x=>new Entry(x,x.Group,0,Kind:x.Effective(protectedKeys),Verified:configs.Get(x)?.Info)));
        }
        Bases.ItemsSource=rows;
        if(picked.Length>0)SetSelection(picked,rows.Where(r=>pickedRows.Contains(r.RowKey)));
        if(Bases.SelectedItems.Count==0)
            Bases.SelectedItem=rows.FirstOrDefault(x=>x.RowKey.Equals(key,StringComparison.OrdinalIgnoreCase))??
                rows.FirstOrDefault(x=>x.Item!=null && x.Item.Id==select)??rows.FirstOrDefault(x=>x.Item!=null)??rows.FirstOrDefault();
        if(scroll!=null && Bases.SelectedIndex>=0 && oldIndex>=0)
        {
            Bases.UpdateLayout();
            scroll.ScrollToVerticalOffset(Math.Max(0,offset+Bases.SelectedIndex-oldIndex));
            Bases.UpdateLayout();
        }
        else if(Bases.SelectedItem!=null) Bases.ScrollIntoView(Bases.SelectedItem);
        Empty.Text=rows.Count>0?"":term!=""?"Совпадений нет":tab==1?"Нет избранных баз":tab==2?"История пуста":"Добавьте базу или выполните поиск на диске";
        Count.Text=$"Баз: {items.Count} из {list.Bases.Count}";
        for(int i=0;i<Tabs.Children.Count;i++)
            ((Button)Tabs.Children[i]).Background=ColorOf(i==tab?"#FFEB91":"#F8F8F8");
        ShowAddress();
        ReviewSchedules();
    }
    void Commit(Action<Library> change, Guid? select=null,bool history=false)
    {
        var copy=Clone(list);
        change(copy);
        Store.Save(copy,historyOnly:history);
        list=copy;
        Refresh(select);
    }
    void Edit(bool add=false)
    {
        var b=add ? new Base{Group=Group,Version=Branch.SelectedIndex==2?"8.5":"8.3"}:Clone(Current);
        var copy=Clone(list);
        try
        {
            if (!Editor.Edit(copy,vault,b)) return;
            if(add) copy.Bases.Add(b); else copy.Bases[copy.Bases.FindIndex(x=>x.Id==b.Id)]=b;
            if(!Protection.AllowChanges(list,copy))return;
            var previous=list.Bases.Find(x=>x.Id==b.Id);
            if(previous?.Cipher!=null && b.Cipher!=null &&
                (!previous.Key.Equals(b.Key,StringComparison.OrdinalIgnoreCase) ||
                 !previous.Repository.Equals(b.Repository,StringComparison.OrdinalIgnoreCase) ||
                 !previous.Platform.Equals(b.Platform,StringComparison.OrdinalIgnoreCase)) &&
                 !Ask($"У «{b.Name}» изменилось подключение, путь к хранилищу или EXE. Оставить сохранённые профили для новых параметров?\n{b.Location()}\n{b.Repository}\n{b.Platform}\n\nПри отказе изменения не сохранятся."))return;
            if(add || previous?.Group!=b.Group)TreeLayout.Reveal(copy,b.Group);
            Store.Save(copy);
            list=copy;
            if(!b.IsWeb)Guard(()=>ApplyScheduleEdits(b));
            if(previous!=null && (previous.Config!=b.Config || previous.Release!=b.Release || previous.Key!=b.Key))
                configs.Forget(b);
            if(add) {tab=0;Search.Clear();Branch.SelectedIndex=0;}
            Refresh(b.Id);
        }
        finally { if(list.Check!=copy.Check) vault.Dispose(); }
    }
    void AddGroup()
    {
        var t=Input(Group.Length>0?Group+"\\":"");
        if(Dialog("Новая группа",Stack(Label("Путь группы, например Работа\\Клиенты"),t),()=>{
            var group=t.Text.Trim().Replace('/','\\').Trim('\\');
            if(group=="" || group.Contains("\\\\")) throw new InvalidDataException("Укажите название группы.");
            Commit(x=>{x.Groups.Add(group);TreeLayout.Reveal(x,group);});
        },"Добавить",420)){tab=0;Refresh();}
    }
    void Remove()
    {
        if(Multiple)return;
        if(Selected is {} b)
        {
            if(Protection.Allow(list,b,"Убрать запись из списка") && Ask($"Убрать «{b.Name}» из списка?\n\nДанные базы останутся на месте.","Убрать из списка","Удаление записи",true))
                Commit(x=>x.Bases.RemoveAll(y=>y.Id==b.Id));
        }
        else if(Group!="")
        {
            string g=Group;
            bool Inside(string s)=>s.Equals(g,StringComparison.OrdinalIgnoreCase)||s.StartsWith(g+"\\",StringComparison.OrdinalIgnoreCase);
            if(list.Bases.Any(x=>Inside(x.Group))) throw new InvalidOperationException("Сначала переместите базы из этой группы.");
            if(Ask($"Убрать группу «{g}»?","Удалить группу","Удаление группы",true)) Commit(x=>{
                x.Groups.RemoveAll(Inside);
                x.CollapsedGroups.RemoveAll(Inside);
                x.TreeOrder.RemoveAll(k=>k.StartsWith("G:") && Inside(k[2..]));
            });
        }
    }
    void Star()
    {
        if(Multiple){FavoritePicked(Picked().Any(x=>!x.Favorite));return;}
        var b=Current;
        Commit(x=>x.Bases.Single(y=>y.Id==b.Id).Favorite=!b.Favorite);
    }
    Accounts Credentials(Base b)
    {
        if(b.Cipher!=null) Unlock(vault,list);
        return vault.Open(b);
    }
    void Open()
    {
        if (Selected!=null) Start(!Current.IsWeb && Current.OpenDesigner);
        else if(Bases.SelectedItem is Entry row)ToggleGroup(row);
    }
    void Start(bool alternate)
    {
        StartBase(Current,alternate);
    }
    void StartBase(Base b,bool alternate)
    {
        if(b.UseBrowser(alternate))
        {
            Guard(async()=>{
                if(preparing || busy)throw new InvalidOperationException("Дождитесь завершения текущей операции.");
                var request=WebPublication.Open(b.WebUrl!);
                await Work("Открытие публикации…",()=>Task.Run(()=>{Process.Start(request)?.Dispose();}));
                AfterStart(b,"Браузер");
            });
            return;
        }
        var login=Credentials(b);
        PrepareStart(b,()=>Launch.Build(b,login,!b.IsWeb && alternate));
    }
    bool preparing;
    void PrepareStart(Base b,Func<ProcessStartInfo> build,Action? before=null)=>Guard(async()=>{
        if(preparing || busy)throw new InvalidOperationException("Дождитесь окончания текущей операции.");
        CheckNotScheduled(b);
        preparing=true;
        Status.Text="Проверка пути и платформы · "+b.Name;
        try
        {
            var request=list;
            var (info,version)=await PathProbe.Files.Read(()=>{
                var start=build();
                return (start,FileVersionInfo.GetVersionInfo(start.FileName).FileVersion);
            },12000);
            if(!sessionRunning)return;
            if(list!=request || !IsEnabled || BlockingDialog!=null)
                throw new InvalidOperationException("Запуск отменён. Проверьте настройки базы и повторите попытку.");
            CheckNotScheduled(b);
            before?.Invoke();
            await StartSession(b,info,version);
        }
        catch {if(sessionRunning)ShowAddress();throw;}
        finally {preparing=false;}
    });
    internal async Task<int> StartSession(Base b,ProcessStartInfo info,string? version=null)
    {
        CheckNotScheduled(b);
        if(busy)throw new InvalidOperationException("Дождитесь завершения текущей операции.");
        int pid=0;
        await Work("Запуск · "+b.Name,async()=>pid=await Task.Run(()=>StartProcess(info)));
        AfterStart(b,version??b.Version);
        return pid;
    }
    static int StartProcess(ProcessStartInfo info)
    {
        try
        {
            using var process=Process.Start(info)??throw new InvalidOperationException("Не удалось запустить "+info.FileName);
            return process.Id;
        }
        catch(System.ComponentModel.Win32Exception ex)
        {
            if(ex.NativeErrorCode==1223)throw new OperationCanceledException();
            throw new InvalidOperationException("Не удалось запустить "+info.FileName+"\n"+ex.Message+
                "\nПроверьте файл, разрядность и права запуска в «Сервис → Установленные платформы».",ex);
        }
    }
    void AfterStart(Base b,string version)
    {
        Commit(x=>x.Bases.Single(y=>y.Id==b.Id).LastUsed=DateTime.Now,b.Id,true);
        Status.Text="Запущено: "+b.Name+"   •   "+version;
        if(minimizeAfterLaunch && IsVisible)
        {
            // Do not leave a hidden HWND minimized while the new client is starting.
            if(minimizeToTray)HideToTray();
            else WindowState=WindowState.Minimized;
        }
    }

    void Shortcut(KeyEventArgs e)
    {
        var m=Keyboard.Modifiers;
        var k=e.Key==Key.System?e.SystemKey:e.Key;
        if(cancelMove!=null)
        {
            if(k==Key.Escape)cancelMove();
            e.Handled=true;
            return;
        }
        if(m==ModifierKeys.Control && k==Key.A && Bases.IsKeyboardFocusWithin)
            SetSelection(Bases.Items.OfType<Entry>().Where(x=>x.Item!=null).Select(x=>x.Item!.Id));
        else if(m==ModifierKeys.Control && k==Key.F){Search.Focus();Search.SelectAll();}
        else if(m==ModifierKeys.Alt && k is Key.Up or Key.Down && TreeRow!=null && Bases.IsKeyboardFocusWithin)
            OrderLevel(k==Key.Up?-1:1);
        else if(m==ModifierKeys.Control && k==Key.G && (Multiple || Selected!=null))MovePicked();
        else if(m==ModifierKeys.Control && k==Key.G && TreeRow!=null)ChooseGroupDestination();
        else if(Multiple && m==(ModifierKeys.Control|ModifierKeys.Shift) && k==Key.V)VersionPicked();
        else if(Multiple && k==Key.Escape)CollapseSelection();
        else if(Multiple && (k is Key.Enter or Key.F2 || k==Key.Delete && !Search.IsKeyboardFocusWithin ||
            m==ModifierKeys.Control && k is Key.I or Key.U || m==(ModifierKeys.Control|ModifierKeys.Shift) && k is Key.F5 or Key.F7))
        {
            e.Handled=true;
            return;
        }
        else if(m==ModifierKeys.Control && k==Key.U) ChooseUser(Current);
        else if(m==ModifierKeys.Control && k==Key.I) ShowInfo(Current);
        else if(m==ModifierKeys.Alt && k==Key.Enter) Edit();
        else if(m==ModifierKeys.Control && k==Key.Enter) Start(true);
        else if(m==ModifierKeys.Shift && k==Key.Enter) LaunchOnce(true);
        else if(m==(ModifierKeys.Control|ModifierKeys.Shift) && k==Key.Enter) LaunchOnce(false);
        else if(m==ModifierKeys.Control && k==Key.D) Star();
        else if(m==ModifierKeys.Control && k==Key.S) SaveCopy();
        else if(m==ModifierKeys.Control && k==Key.R) RestoreList();
        else if(m==(ModifierKeys.Control|ModifierKeys.Shift) && k==Key.F5) Guard(()=>BackupDialog(false));
        else if(m==(ModifierKeys.Control|ModifierKeys.Shift) && k==Key.F7) Guard(()=>BackupDialog(true));
        else if(k==Key.Escape) {Search.Clear();Bases.Focus();}
        else if(k==Key.Enter && (Search.IsKeyboardFocusWithin || Bases.IsKeyboardFocusWithin)) Open();
        else if(k==Key.F5) {PlatformCatalog.Invalidate();_=PlatformCatalog.LoadAsync();Refresh();}
        else if(k==Key.Insert) Edit(true);
        else if(k==Key.Delete && !Search.IsKeyboardFocusWithin) Remove();
        else if(k==Key.F2) Edit();
        else return;
        e.Handled=true;
    }
    event Action? RefreshCommands;
    void BuildMenus()
    {
        MenuItem Menu(string title)
        {
            var item=new MenuItem{Header=title};
            Menus.Items.Add(item);
            return item;
        }
        static void Link(ItemsControl parent,string title,Action act,string key="")
        {
            AddAction(parent,title,act,key);
        }
        var bases=Menu("Базы");
        var context=new ContextMenu();
        Bases.ContextMenu=context;
        foreach (var p in new ItemsControl[]{bases,context})
        {
            void LaunchItem(bool alternate)
            {
                var item=AddAction(p,alternate?"Конфигуратор":"1С:Предприятие",()=>Start(alternate),alternate?"Ctrl+Enter":"Enter");
                RefreshCommands+=()=>{
                    string title=Selected?.ActionTitle(alternate)??(alternate?"Конфигуратор":"1С:Предприятие");
                    if(item.Header as string!=title){item.Header=title;item.Icon=MenuArt.Icon(title);}
                };
            }
            LaunchItem(false);
            LaunchItem(true);
            Link(p,"Выбрать пользователя…",()=>ChooseUser(Current),"Ctrl+U");
            var once=CommandItem("Разовый запуск");
            Link(once,"Другой пользователь…",()=>LaunchOnce(true),"Shift+Enter");
            Link(once,"С параметрами…",()=>LaunchOnce(false),"Ctrl+Shift+Enter");
            p.Items.Add(once);
            p.Items.Add(new Separator());
            Link(p,"Добавить базу…",()=>Edit(true),"Ins");
            Link(p,"Создать группу…",AddGroup);
            Link(p,"В избранное / из избранного",Star,"Ctrl+D");
            var order=OrderMenu();
            p.Items.Add(order);
            Bases.SelectionChanged+=(_,_)=>order.IsEnabled=TreeRow is {Item:not null};
            var move=AddAction(p,"Переместить в группу…",MovePicked,"Ctrl+G");
            Bases.SelectionChanged+=(_,_)=>move.IsEnabled=Selected!=null;
            var folder=AddAction(p,"Открыть каталог",()=>Explorer(Current.IsFile?Full(Current.Folder):throw new InvalidOperationException("Выберите файловую базу.")));
            RefreshCommands+=()=>folder.IsEnabled=Selected is {IsFile:true};
            Link(p,"Убрать из списка…",Remove,"Del");
            p.Items.Add(new Separator());
            var cache=CommandItem("Очистить кеш");
            Link(cache,"Программный…",()=>QuickCache(true,false));
            Link(cache,"Пользовательский…",()=>QuickCache(false,true));
            Link(cache,"Оба…",()=>QuickCache(true,true));
            Link(cache,"Выборочная очистка…",ClearCache);
            p.Items.Add(cache);
            var backup=AddAction(p,"Резервное копирование…",()=>Guard(()=>BackupDialog(false)),"Ctrl+Shift+F5");
            var restore=AddAction(p,"История и восстановление…",()=>Guard(()=>BackupDialog(true)),"Ctrl+Shift+F7");
            var copy=AddAction(p,"Создать копию базы…",()=>Guard(()=>CopyDialog(Current,null)));
            RefreshCommands+=()=>backup.IsEnabled=restore.IsEnabled=copy.IsEnabled=Selected is {IsWeb:false};
            var integrity=CommandItem("Проверить целостность…");
            integrity.IsEnabled=false;
            RefreshCommands+=()=>integrity.IsEnabled=Selected is {IsFile:true};
            integrity.Click+=(_,_)=>Guard(IntegrityDialog);
            p.Items.Add(integrity);
            p.Items.Add(new Separator());
            Link(p,"Карточка базы…",()=>ShowInfo(Current),"Ctrl+I");
            Link(p,"Свойства информационной базы…",()=>Edit(),"Alt+Enter");
        }
        var files=Menu("Список баз");
        InitGroupMenu();
        InitBatch(bases,context);
        Link(files,"Настроить колонки…",EditColumns);
        files.Items.Add(new Separator());
        Link(files,"Найти базы на диске…",()=>Guard(Scan));
        var exchange=CommandItem("Обмен с 1С");
        Link(exchange,"Получить из штатного списка…",()=>Guard(()=>ExchangeLists(false)));
        Link(exchange,"Передать в штатный список…",()=>Guard(()=>ExchangeLists(true)));
        Link(exchange,"Общие списки…",()=>Guard(CommonLists));
        Link(exchange,"Из файла .v8i или .v8sx…",ImportFile);
        files.Items.Add(exchange);
        files.Items.Add(new Separator());
        Link(files,"Сохранить копию списка…",SaveCopy,"Ctrl+S");
        Link(files,"Восстановить список…",RestoreList,"Ctrl+R");
        Link(files,"Открыть папку сохранений",()=>{Directory.CreateDirectory(Snapshots);Explorer(Snapshots);});
        var service=Menu("Сервис");
        Link(service,"Расписание копий…",ScheduleOverview);
        Link(service,"Свернуть в трей",HideToTray);
        Link(service,"Очистить кеш…",ClearCache);
        Link(service,"Установленные платформы…",ShowPlatforms);
        Link(service,"Заблокировать пароли",()=>{vault.Dispose();Status.Text="Хранилище закрыто";});
        Link(service,"Сменить мастер-пароль…",ChangePassword);
        Link(service,"Настройки…",Settings);
        var help=Menu("Справка");
        Link(help,"Руководство пользователя",()=>GuideWindow.Open(this),"F1");
        Link(help,"Диагностический отчёт…",ShowReport);
        Link(help,"Проверить обновления…",()=>Guard(()=>Update(true)));
        help.Items.Add(new Separator());
        Link(help,"О программе",()=>AboutWindow.Open(this));

        void Tool(string title,string tip,Action action,bool single=false)
        {
            var btn=Btn("",action,tip);
            btn.Content=MenuArt.Icon(title);
            btn.Padding=new Thickness(6,5,6,5);
            btn.Background=btn.BorderBrush=Brushes.Transparent;
            Tools.Children.Add(btn);
            if(single)singleActions.Add(btn);
        }
        Tool("Добавить базу…","Добавить базу (Ins)",()=>Edit(true));
        Tool("Создать группу…","Создать группу",AddGroup);
        Tool("Свойства информационной базы…","Свойства (Alt+Enter)",()=>Edit(),single:true);
        Tool("Убрать из списка…","Убрать из списка (Del)",Remove,single:true);
        Tool("Избранное","Избранное (Ctrl+D)",Star);
        Tool("Найти базы на диске…","Найти базы на диске",()=>Guard(Scan));
        Tool("Сохранить копию списка…","Сохранить копию списка (Ctrl+S)",SaveCopy);
        Tool("Восстановить список…","Восстановить список (Ctrl+R)",RestoreList);
        Tool("Настройки…","Настройки",Settings);

        void SideButton(string title,string text,Action action,bool batch=false)
        {
            var b=Btn("",action);
            var image=MenuArt.Icon(title)!;
            image.Margin=new Thickness(3,1,4,1);
            var caption=Label(text);
            b.Content=Row(image,caption);
            if(title is "1С:Предприятие" or "Конфигуратор")
                RefreshCommands+=()=>{
                    string current=Selected?.ActionTitle(title=="Конфигуратор")??title;
                    if(caption.Text==current)return;
                    caption.Text=current;
                    image.Source=MenuArt.Source(current);
                };
            if(title is "Резервное копирование…" or "История и восстановление…")
                RefreshCommands+=()=>b.IsEnabled=Selected is {IsWeb:false};
            b.HorizontalContentAlignment=HorizontalAlignment.Left;b.Padding=new Thickness(4,3,4,3);
            Side.Children.Add(b);
            if(!batch)singleActions.Add(b);
        }
        SideButton("1С:Предприятие","1С:Предприятие",()=>Start(false));
        SideButton("Конфигуратор","Конфигуратор",()=>Start(true));
        Side.Children.Add(new Separator{Margin=new Thickness(4,9,4,9)});
        SideButton("Свойства информационной базы…","Свойства",()=>Edit());
        SideButton("Очистить кеш","Очистить кеш",ClearCache,batch:true);
        SideButton("Резервное копирование…","Сделать копию",()=>Guard(()=>BackupDialog(false)));
        SideButton("История и восстановление…","Восстановить",()=>Guard(()=>BackupDialog(true)));
        foreach(string caption in new[]{"Все базы","Избранное","История"})
        {
            int i=Tabs.Children.Count;
            Tabs.Children.Add(Btn(caption,()=>{tab=i;Refresh();}));
        }
    }
    static void Explorer(string dir)=>Guard(async()=>{
        if(!await PathProbe.Files.Read(()=>Directory.Exists(dir)))throw new DirectoryNotFoundException(dir);
        Process.Start(new ProcessStartInfo("explorer.exe"){ArgumentList={dir}})?.Dispose();
    });
}
