using System.ComponentModel;


namespace Starter;

sealed record FileSummary(string Size,string Modified)
{
    public static FileSummary Read(Base item)
    {
        if(item.Remote)return new("—","—");
        try
        {
            var file=new FileInfo(Path.Combine(Full(item.Folder),"1Cv8.1CD"));
            return new(Cache.Format(file.Length),file.LastWriteTime.ToString("dd.MM.yyyy HH:mm"));
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {return new("Недоступно","Недоступно");}
    }
}

// WPF requests these properties only for realized cells of visible columns.
sealed class FileDetails(Base? item) : INotifyPropertyChanged
{
    static readonly SemaphoreSlim readers=new(4);
    FileSummary? value;
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Size=>Get().Size;
    public string Modified=>Get().Modified;
    FileSummary Get()
    {
        if(value!=null)return value;
        if(item==null)return value=new("","");
        if(item.Remote)return value=new("—","—");
        value=new("…","…");
        _=Load(item);
        return value;
    }
    async Task Load(Base b)
    {
        if(!await readers.WaitAsync(TimeSpan.FromSeconds(6)))value=new("Недоступно","Недоступно");
        else
        {
            try {value=await Task.Run(()=>FileSummary.Read(b));}
            finally {readers.Release();}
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
        var card=new Window{Title="Карточка базы",Owner=this,Width=670,MinWidth=460,
            SizeToContent=SizeToContent.Height,MaxHeight=SystemParameters.WorkArea.Height-20,
            WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var rows=Stack();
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
        Add(b.Remote?"Сервер и база":"Каталог",b.Location());
        Add("Идентификатор",b.Id.ToString());
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(stopChecks.Token);
        var status=Add("Подключение",b.Remote?"Проверка порта без входа в 1С":"…");
        var test=Btn("Проверить",()=>Guard(async()=>{
            status.Text="Проверка…";
            status.Text=await Diagnostics.Connection(b,cancel.Token);
        }));
        var connectionRow=(DockPanel)status.Parent;
        DockPanel.SetDock(test,Dock.Right);
        connectionRow.Children.Insert(1,test);
        var size=b.Remote?null:Add("Размер 1Cv8.1CD");
        var modified=b.Remote?null:Add("Дата изменения");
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
        rows.Children.Add(options);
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
        autoCheck.Click+=(_,_)=>Run(()=>{
            try
            {
                bool enable=autoCheck.IsChecked==true;
                var approval=enable?ToolApproval.Capture(b):null;
                if(approval!=null && !approval.Confirm("Разрешить фоновое чтение конфигурации «"+b.Name+"»?"))return;
                configs.SetAuto(b,enable,approval);
            }
            finally {ShowCheck(b.Id);}
        });
        ShowCheck(b.Id);
        CheckChanged+=ShowCheck;
        rows.Children.Add(Header("Запуск"));
        var mode=Combo(["1С:Предприятие","Конфигуратор"],b.OpenDesigner?"Конфигуратор":"1С:Предприятие");
        rows.Children.Add(Field("Режим",mode));
        Add("В свойствах",$"{b.Version} · {b.Bits} · {b.Client}");
        var client=Add("Будет запущен");
        var exe=Add("Файл");
        var reason=Add("Выбор версии");
        rows.Children.Add(Header("История"));
        Add("Последний запуск",b.LastUsed?.ToString("dd.MM.yyyy HH:mm")??"Нет данных");
        var backup=Add("Успешная копия");
        var copy=Btn("Скопировать",()=>Clipboard.SetText(b.Name+"\n"+string.Join("\n",fields.Select(x=>x.Item1+": "+x.Item2.Text))));
        var close=Btn("Закрыть",card.Close);
        close.IsCancel=true;
        var bottom=Row(copy,close);
        bottom.HorizontalAlignment=HorizontalAlignment.Right;
        bottom.Margin=new Thickness(0,8,0,0);
        DockPanel.SetDock(bottom,Dock.Bottom);
        var panel=new DockPanel{Margin=new Thickness(12)};
        panel.Children.Add(bottom);
        panel.Children.Add(new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=Brushes.White,Padding=new Thickness(9)});
        card.Content=panel;
        int request=0;
        async Task ResolveClient()
        {
            int token=++request;
            bool designer=mode.SelectedIndex==1;
            client.Text=exe.Text=reason.Text="…";
            var info=await Task.Run(()=>ClientInfo.Read(b,designer));
            if(token!=request)return;
            client.Text=info.Details;exe.Text=info.Path;reason.Text=info.Reason;
        }
        mode.SelectionChanged+=(_,_)=>Guard(ResolveClient);
        card.Loaded+=(_,_)=>{
            Guard(ResolveClient);
            if(!b.Remote)Guard(async()=>status.Text=await Diagnostics.Connection(b,cancel.Token));
            if(!b.Remote)Guard(async()=>{
                var stats=await Task.Run(()=>FileSummary.Read(b));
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
