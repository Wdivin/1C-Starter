using System.ComponentModel;
using System.Reflection.PortableExecutable;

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
            using var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            using var pe=new PEReader(stream);
            string bits=pe.PEHeaders.CoffHeader.Machine switch
            {
                Machine.I386=>"x86",Machine.Amd64=>"x64",Machine.Arm64=>"ARM64",_=>"неизвестная разрядность"
            };
            var client=designer?"Конфигуратор":System.IO.Path.GetFileName(path).Equals("1cv8c.exe",StringComparison.OrdinalIgnoreCase)
                ?"Тонкий клиент":"Толстый клиент";
            return new($"{client} · {FileVersionInfo.GetVersionInfo(path).FileVersion} · {bits}",path,reason);
        }
        catch(Exception ex) when(ex is IOException or InvalidOperationException or UnauthorizedAccessException or BadImageFormatException or ArgumentException)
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
        if(b.Config!="" || b.Release!="")Add("Конфигурация",(b.Config+" "+b.Release).Trim());
        var size=b.Remote?null:Add("Размер 1Cv8.1CD");
        var modified=b.Remote?null:Add("Дата изменения");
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
        card.ShowDialog();
    }
}
