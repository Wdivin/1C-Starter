using System.ComponentModel;


namespace Starter;

public sealed class RowHint:System.Windows.Data.IMultiValueConverter
{
    public object Convert(object[] values,Type targetType,object parameter,System.Globalization.CultureInfo culture)
        =>string.Concat(values.OfType<string>());
    public object[] ConvertBack(object value,Type[] targetTypes,object parameter,System.Globalization.CultureInfo culture)
        =>throw new NotSupportedException();
}

sealed record FileSummary(string Size,string Modified,bool Missing=false,string Explanation="")
{
    internal static FileSummary Unavailable(string reason)=>new("Недоступно","Недоступно",false,reason);
    public static FileSummary Read(Base item)
    {
        if(!item.IsFile)return new("—","—");
        try
        {
            var path=Full(item.Folder);
            var file=new FileInfo(Path.Combine(path,"1Cv8.1CD"));
            file.Refresh();
            if(!file.Exists)
            {
                // FileInfo.Exists also returns false for access/network errors.
                try {_=File.GetAttributes(file.FullName);}
                catch(Exception ex) when(ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    if(Directory.Exists(path) || Directory.Exists(Path.GetPathRoot(path)))
                        return new("Не найдена","—",true,"Файл 1Cv8.1CD не найден. Проверьте путь в F2 → Подключение. Для обновления нажмите F5.");
                    return Unavailable("Диск или сетевая папка недоступны. Повторите проверку по F5.");
                }
                file.Refresh();
            }
            return new(Cache.Format(file.Length),file.LastWriteTime.ToString("dd.MM.yyyy HH:mm"));
        }
        catch(UnauthorizedAccessException){return Unavailable("Нет прав на чтение файла базы.");}
        catch(Exception e) when(e is IOException or ArgumentException or NotSupportedException)
        {return Unavailable("Не удалось проверить файл 1Cv8.1CD. Повторите проверку по F5.");}
    }
}

// Only realized rows trigger checks, even when both metadata columns are hidden.
sealed class FileDetails(Base? item) : INotifyPropertyChanged
{
    static readonly SemaphoreSlim localReaders=new(4),networkReaders=new(2);
    FileSummary? value;
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Size=>Get().Size;
    public string Modified=>Get().Modified;
    public bool Missing=>Get().Missing;
    public string ExtraHint=>Get().Explanation is {Length:>0} text?"\n"+text:"";
    FileSummary Get()
    {
        if(value!=null)return value;
        if(item==null)return value=new("","");
        if(!item.IsFile)return value=new("—","—");
        value=new("…","…");
        _=Load(item);
        return value;
    }
    async Task Load(Base b)
    {
        var readers=Full(b.Folder).StartsWith(@"\\",StringComparison.Ordinal)?networkReaders:localReaders;
        var timeout=TimeSpan.FromSeconds(5);
        if(!await readers.WaitAsync(timeout))value=FileSummary.Unavailable("Проверка недоступна. Нажмите F5 для повтора.");
        else
        {
            // A timed-out network read still owns its slot until the OS returns.
            var read=Task.Run(()=>{
                try {return FileSummary.Read(b);}
                finally {readers.Release();}
            });
            try {value=await read.WaitAsync(timeout);}
            catch(TimeoutException){value=FileSummary.Unavailable("Папка не ответила за 5 секунд. Повторите проверку по F5.");}
        }
        PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(null));
    }
}

record ClientInfo(string Details,string Path,string Reason)
{
    public static ClientInfo Read(Base b,bool designer)
    {
        string reason=b.Platform!=""?"Файл задан в свойствах":
            b.Version.Split('.').Length==4?"Закреплён релиз "+b.Version:"Последний установленный релиз "+b.Version+".*";
        try
        {
            var path=Launch.Resolve(b,designer);
            if(b.Platform!="" && !Full(b.Platform).Equals(path,StringComparison.OrdinalIgnoreCase))
                reason="Конфигуратор из каталога выбранного клиента";
            var bits=Platform.Architecture(path);
            if(b.Platform=="")
            {
                var p=Platform.Installed().FirstOrDefault(x=>x.Bin.Equals(System.IO.Path.GetDirectoryName(path),StringComparison.OrdinalIgnoreCase));
                if(p!=null)reason+=" · "+p.Source;
            }
            var client=designer?"Конфигуратор":System.IO.Path.GetFileName(path).Equals("1cv8c.exe",StringComparison.OrdinalIgnoreCase)
                ?"Тонкий клиент":"Толстый клиент";
            return new($"{client} · {FileVersionInfo.GetVersionInfo(path).FileVersion} · {bits}",path,reason);
        }
        catch(Exception ex) when(ex is IOException or InvalidOperationException or UnauthorizedAccessException or BadImageFormatException or ArgumentException or InvalidDataException or System.ComponentModel.Win32Exception)
        {return new("Недоступно",ex.Message,reason);}
    }
}

public partial class Main
{
    internal void ShowInfo(Base b)
    {
        var kind=b.Effective(Protection.ProtectedKeys(list));
        var card=new DialogWindow("Карточка базы",this){Width=670,MinWidth=460,MinHeight=300,
            SizeToContent=SizeToContent.Height,MaxHeight=SystemParameters.WorkArea.Height-20};
        var rows=Stack();
        if(b.IsWeb)card.Tag="Веб-публикации";
        var fields=new List<(string,TextBlock)>();
        TextBlock Add(string label,string value="…")
        {
            var field=Label(value);
            fields.Add((label,field));
            rows.Children.Add(Field(label,field));
            return field;
        }
        rows.Children.Add(Header(b.Name));
        Add("Назначение",kind.Title()+(kind!=b.Kind?" · совпадает с адресом рабочей базы":""));
        Add("Группа",b.Group==""?"Корень списка":b.Group);
        Add(b.IsWeb?"Веб-публикация":b.Remote?"Сервер и база":"Каталог",b.Location());
        Add("Идентификатор",b.Id.ToString());
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(stopChecks.Token);
        var status=Add("Подключение",b.IsWeb?"Проверка адреса без входа в 1С":b.Remote?"Проверка порта без входа в 1С":"…");
        var test=new Button{Content="Проверить"};
        test.Click+=(_,_)=>Guard(async()=>{
            test.IsEnabled=false;
            status.Text="Проверка…";
            try {status.Text=await Diagnostics.Connection(b,cancel.Token);}
            finally {test.IsEnabled=true;}
        });
        var connectionRow=(DockPanel)status.Parent;
        DockPanel.SetDock(test,Dock.Right);
        connectionRow.Children.Insert(1,test);
        var size=b.IsFile?Add("Размер 1Cv8.1CD"):null;
        var modified=b.IsFile?Add("Дата изменения"):null;
        rows.Children.Add(Header("Основная конфигурация"));
        string original=(b.Config+" "+b.Release).Trim();
        var detected=Add("Имя и релиз");
        if(original!="")Add(b.InheritedConfiguration?"Из исходной базы":"В свойствах",original);
        var checkedAt=Add("Проверка");
        var autoCheck=Check("Проверять в фоне раз в сутки",configs.Get(b)?.Auto==true);
        autoCheck.ToolTip="При открытии стартера и далее раз в сутки через Конфигуратор. При закрытом хранилище — после разблокировки.";
        var update=Btn("Обновить сведения",()=>Guard(()=>CheckConfiguration(b,true,cancel.Token)),
            "Чтение имени и версии основной конфигурации с правами Конфигуратора");
        var reset=new Button{Content="Сбросить",ToolTip="Удалить полученные сведения и отключить проверку для этой базы. Ручные значения сохранятся."};
        reset.Click+=(_,_)=>Run(()=>{
            configs.Forget(b); autoCheck.IsChecked=false; ShowCheck(b.Id); Refresh(b.Id);
        });
        var options=new WrapPanel();
        foreach(var control in new UIElement[]{update,reset,autoCheck})options.Children.Add(control);
        if(!b.IsWeb)rows.Children.Add(options);
        else ((FrameworkElement)checkedAt.Parent).Visibility=Visibility.Collapsed;
        void ShowCheck(Guid id)
        {
            if(id!=b.Id)return;
            var state=configs.Get(b);
            autoCheck.IsChecked=state?.Auto==true;
            var info=state?.Info;
            detected.Text=info!=null?info.Name+" · "+(info.Version==""?"релиз не указан":info.Version):
                original==""?"Не определены":b.InheritedConfiguration?"Копия ещё не проверена":"Указаны вручную";
            string last=state?.Confirmed?.ToString("dd.MM.yyyy HH:mm")??"Ещё не выполнялась";
            checkedAt.Text=checking.Contains(id)?"Чтение через Конфигуратор…":
                state?.Error is {Length:>0}?$"{state.Attempt:dd.MM.yyyy HH:mm} · {state.Error}"+
                (state.Confirmed!=null?"\nПоследняя успешная: "+last:""):last;
            update.IsEnabled=reset.IsEnabled=autoCheck.IsEnabled=!checking.Contains(id);
            reset.Visibility=state==null?Visibility.Collapsed:Visibility.Visible;
        }
        autoCheck.Click+=(_,_)=>Guard(async()=>{
            autoCheck.IsEnabled=false;
            try
            {
                bool enable=autoCheck.IsChecked==true;
                var approval=enable?await PathProbe.Files.Read(()=>ToolApproval.Capture(b),15000):null;
                if(!card.IsVisible)return;
                if(approval!=null && !approval.Confirm("Разрешить фоновое чтение конфигурации «"+b.Name+"»?"))return;
                configs.SetAuto(b,enable,approval);
            }
            finally {ShowCheck(b.Id);}
        });
        ShowCheck(b.Id);
        CheckChanged+=ShowCheck;
        rows.Children.Add(Header("Запуск"));
        var mode=b.IsWeb?Combo([WebPublication.Thin,WebPublication.Browser],b.ActionTitle(false)):
            Combo(["1С:Предприятие","Конфигуратор"],b.OpenDesigner?"Конфигуратор":"1С:Предприятие");
        rows.Children.Add(Field("Режим",mode));
        Add("В свойствах",b.IsWeb?b.ActionTitle(false):$"{b.Version} · {b.Bits} · {b.Client}");
        var client=Add("Будет запущен");
        var exe=Add("Файл");
        var reason=Add("Выбор версии");
        rows.Children.Add(Header("История"));
        Add("Последний запуск",b.LastUsed?.ToString("dd.MM.yyyy HH:mm")??"Нет данных");
        var backup=Add("Успешная копия");
        if(b.IsWeb)((FrameworkElement)backup.Parent).Visibility=Visibility.Collapsed;
        var copy=Btn("Скопировать",()=>Clipboard.SetText(b.Name+"\n"+string.Join("\n",fields.Select(x=>x.Item1+": "+x.Item2.Text))));
        var close=Btn("Закрыть",card.Close);
        close.IsCancel=true;
        close.MinWidth=96;
        close.Tag="Primary";
        card.Content=WithFooter(new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Background=Brushes.White,Padding=new Thickness(9)},close,copy);
        int request=0;
        async Task ResolveClient()
        {
            int token=++request;
            ((FrameworkElement)exe.Parent).Visibility=b.IsWeb && mode.SelectedIndex==1?Visibility.Collapsed:Visibility.Visible;
            if(b.IsWeb && mode.SelectedIndex==1)
            {
                client.Text="Браузер по умолчанию";
                exe.Text="—";
                reason.Text="Платформа не требуется";
                return;
            }
            bool designer=mode.SelectedIndex==1;
            client.Text=exe.Text=reason.Text="…";
            ClientInfo info;
            try {info=await PathProbe.Files.Read(()=>ClientInfo.Read(b,designer),12000);}
            catch(TimeoutException e){info=new("Недоступно","—",e.Message);}
            if(token!=request)return;
            client.Text=info.Details;exe.Text=info.Path;reason.Text=info.Reason;
        }
        mode.SelectionChanged+=(_,_)=>Guard(ResolveClient);
        card.Loaded+=(_,_)=>{
            Guard(ResolveClient);
            if(b.IsWeb)return;
            if(b.IsFile)Guard(async()=>status.Text=await Diagnostics.Connection(b,cancel.Token));
            if(b.IsFile)Guard(async()=>{
                FileSummary stats;
                try {stats=await PathProbe.Files.Read(()=>FileSummary.Read(b),5000);}
                catch(TimeoutException e){stats=FileSummary.Unavailable(e.Message);}
                size!.Text=stats.Size;modified!.Text=stats.Modified;
            });
            Guard(async()=>{
                try
                {
                    var last=await Task.Run(()=>Backup.History(b).FirstOrDefault(x=>x.Error=="" && x.Files.Count!=0));
                    backup.Text=last==null?"Нет данных":$"{last.Date} · {last.Format} · {last.Size}";
                }
                catch(Exception e) when(e is IOException or JsonException or UnauthorizedAccessException)
                {backup.Text="История недоступна";}
            });
        };
        try {card.ShowDialog();}
        finally {CheckChanged-=ShowCheck;cancel.Cancel();}
        if(IsVisible && Selected?.Id==b.Id)
        {
            // Keep logical focus even if another app currently owns the keyboard.
            System.Windows.Input.FocusManager.SetFocusedElement(this,Bases);
            if(IsActive)Bases.Focus();
        }
    }
}
