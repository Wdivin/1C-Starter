namespace Starter;

static class UI
{
    public static Brush ColorOf(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    public static Window? Owner => Application.Current?.Windows.OfType<Window>().LastOrDefault(x=>x.IsActive && x.IsVisible);
    public static void Tell(string text, bool error=false) =>
        Notice(text,error?"Ошибка":"Стартер 1С",null,error);
    public static bool Ask(string text,string accept="Да",string title="Подтверждение",bool danger=false,Window? owner=null)=>
        Notice(text,title,accept,danger,owner);

    static bool Notice(string text,string title,string? accept,bool warning,Window? parent=null,string? path=null)
    {
        var icon=warning?(accept==null?"Ошибка":"Предупреждение"):accept==null?"Карточка базы…":"Руководство пользователя";
        var window=new DialogWindow(title,parent??Owner,icon,guide:false,resize:false){
            Width=Math.Min(path==null?480:525,SystemParameters.WorkArea.Width-16),
            SizeToContent=SizeToContent.Height,Background=Brushes.White};
        TextBox Readable(string value)=>new(){Text=value,TextWrapping=TextWrapping.Wrap,IsReadOnly=true,
            BorderThickness=new Thickness(0),Background=Brushes.Transparent,Padding=new Thickness(0),
            Margin=new Thickness(0),IsTabStop=false,VerticalContentAlignment=VerticalAlignment.Top};
        var message=Stack(Readable(text));
        if(path!=null)
        {
            var file=Readable(path);
            file.Foreground=ColorOf("#294E6D");
            var row=new DockPanel();
            var folder=MenuArt.Icon("Файловая база")!;
            folder.Margin=new Thickness(0,1,8,0);
            folder.VerticalAlignment=VerticalAlignment.Top;
            row.Children.Add(folder);
            row.Children.Add(file);
            message.Children.Add(new Border{Child=row,Background=ColorOf("#EDF4FA"),BorderBrush=ColorOf("#D5E3EE"),
                BorderThickness=new Thickness(1),Padding=new Thickness(10,8,10,8),Margin=new Thickness(0,11,0,9),CornerRadius=new CornerRadius(3)});
            var hint=Label("Проверьте путь в F2 → Подключение и доступ к папке.");
            hint.Margin=new Thickness(0);
            hint.Foreground=ColorOf("#51687A");
            message.Children.Add(hint);
        }
        var dismiss=Btn(accept==null?"Закрыть":accept=="Да"?"Нет":"Отмена",()=>window.DialogResult=accept==null);
        dismiss.IsCancel=true;
        dismiss.IsDefault=accept==null;
        dismiss.MinWidth=92;
        if(accept==null)dismiss.Tag="Primary";
        var actions=Row();
        if(accept!=null)
        {
            var yes=Btn(accept,()=>window.DialogResult=true);
            yes.MinWidth=96;
            yes.Tag=warning?"Danger":"Primary";
            actions.Children.Add(yes);
        }
        actions.Children.Add(dismiss);
        Button? copy=null;
        if(accept==null && (warning || text.Length>110 || text.Contains('\n')))
        {
            copy=Btn(path==null?"Копировать":"Копировать путь",()=>{
                try { Clipboard.SetText(path??text);copy!.Content="Скопировано"; }
                catch(System.Runtime.InteropServices.COMException){copy!.Content="Буфер занят";}
            });
        }
        var details=new ScrollViewer{Content=message,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            MaxHeight=SystemParameters.WorkArea.Height*0.56};
        window.Content=WithFooter(details,actions,copy);
        window.Loaded+=(_,_)=>dismiss.Focus();
        return window.ShowDialog()==true;
    }
    public static async void Guard(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (MissingBaseFile ex)
        {
            Notice($"Не удалось найти файл 1Cv8.1CD для базы «{ex.BaseName}».",
                "База недоступна",null,true,path:ex.FileName);
        }
        catch (Exception ex) { Tell(ex.Message,true); }
    }
    public static void Run(Action action) => Guard(()=>{action(); return Task.CompletedTask;});
    public static TextBlock Label(string text) => new() {Text=text,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,3,4,3)};
    public static TextBlock Header(string text) => new() {Text=text,TextWrapping=TextWrapping.Wrap,Foreground=ColorOf("#196493"),FontWeight=FontWeights.SemiBold,Margin=new Thickness(4,8,0,6)};
    public static TextBox Input(string value="") => new(){Text=value};
    public static ProgressBar ProgressTrack()=>new(){Height=7,IsIndeterminate=true,Margin=new Thickness(4,10,4,6),
        Foreground=ColorOf("#2878AE"),Background=ColorOf("#DCE7EF"),BorderThickness=new Thickness(0)};
    public static CheckBox Check(string label,bool value=false) => new(){Content=label,IsChecked=value};
    public static ComboBox Combo(IEnumerable<string> options,string value,bool editable=false)
    {
        var c=new ComboBox {ItemsSource=options.Distinct().ToList(),IsEditable=editable};
        c.Text=value;
        return c;
    }
    public static Button Btn(string label,Action action, string? tip=null)
    {
        var b = new Button {Content=label,ToolTip=tip,HorizontalContentAlignment=HorizontalAlignment.Center};
        b.Click+=(_,_)=>Run(action);
        return b;
    }
    public static StackPanel Stack(params UIElement[] children)
    {
        var p=new StackPanel();
        foreach (var child in children) p.Children.Add(child);
        return p;
    }
    public static StackPanel Row(params UIElement[] children)
    {
        var p=Stack(children);
        p.Orientation=Orientation.Horizontal;
        return p;
    }
    public static DockPanel Field(string label,FrameworkElement content,Button? button=null,double width=164)
    {
        var row=new DockPanel{Margin=new Thickness(0,1,0,1)};
        if (label!="") {var caption=Label(label); caption.Width=width; row.Children.Add(caption);}
        if (button!=null) {DockPanel.SetDock(button,Dock.Right); row.Children.Add(button);}
        row.Children.Add(content);
        return row;
    }
    internal static bool Pick(CommonDialog picker)=> (Owner is {} owner?picker.ShowDialog(owner):picker.ShowDialog())==true;
    public static string? FolderDialog(string title="Выберите папку")
    {
        var d=new OpenFolderDialog{Title=title};
        return Pick(d)?d.FolderName:null;
    }
    public static string? FileDialog(string filter,string dir="")
    {
        var d=new OpenFileDialog{Filter=filter,InitialDirectory=dir,Title="Выбрать файл · "+filter.Split('|')[0]};
        return Pick(d)?d.FileName:null;
    }
    public static Button Browse(TextBox t,string? filter=null) => Btn("…",()=> t.Text=(filter==null?FolderDialog():FileDialog(filter))??t.Text,"Обзор");
    internal static DockPanel WithFooter(FrameworkElement body,FrameworkElement actions,FrameworkElement? left=null)
    {
        actions.HorizontalAlignment=HorizontalAlignment.Right;
        var bar=new DockPanel();
        DockPanel.SetDock(actions,Dock.Right);
        bar.Children.Add(actions);
        if(left!=null)
        {
            left.HorizontalAlignment=HorizontalAlignment.Left;
            bar.Children.Add(left);
        }
        var footer=new Border{Child=bar,Background=ColorOf("#EFF3F7"),BorderBrush=ColorOf("#DCE4EB"),
            BorderThickness=new Thickness(0,1,0,0),Padding=new Thickness(12,8,12,8)};
        DockPanel.SetDock(footer,Dock.Bottom);
        var panel=new DockPanel();
        panel.Children.Add(footer);
        if(body is StackPanel)
            body=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        body.Margin=new Thickness(12);
        panel.Children.Add(body);
        return panel;
    }
    public static bool Dialog(string title,FrameworkElement body,Action ok,string accept="Сохранить",double width=520,double height=0,Button? extra=null,CheckBox? permission=null,Func<Task>? validateAsync=null)
    {
        var d=new DialogWindow(title,Owner){Width=width,MinWidth=Math.Min(width,Math.Max(420,width-115)),MinHeight=height>0?Math.Min(height,340):150};
        if (height>0) d.Height=height;
        else d.SizeToContent=SizeToContent.Height;
        var apply=Btn(accept,()=>Guard(async()=>{
            if(validateAsync!=null)
            {
                if(!d.IsEnabled)return;
                d.IsEnabled=false;
                try {await validateAsync();}
                finally {d.IsEnabled=true;}
                if(!d.IsVisible)return;
            }
            ok();d.DialogResult=true;
        }));
        if(permission!=null)apply.SetBinding(UIElement.IsEnabledProperty,new System.Windows.Data.Binding("IsChecked"){Source=permission});
        apply.IsDefault=true;
        apply.Tag=title is "Загрузка данных из DT" or "Загрузка конфигурации из CF" or "Защита рабочей базы"?"Danger":"Primary";
        var cancel=Btn("Закрыть",()=>d.DialogResult=false);
        cancel.IsCancel=true;
        cancel.MinWidth=apply.MinWidth=96;
        d.Content=WithFooter(body,Row(apply,cancel),extra);
        return d.ShowDialog()==true;
    }
    public static void Unlock(Vault vault,Library list)
    {
        if (!vault.Locked) return;
        bool create=list.Check=="";
        var pass=new PasswordBox();
        var confirm=new PasswordBox();
        var panel=Stack(Label(create?"Задайте мастер-пароль для входа на любом компьютере. Без него сохранённые данные входа восстановить нельзя.":"Введите мастер-пароль. Хранилище останется открытым до выхода из стартера."),Field("Мастер-пароль",pass));
        if (create) panel.Children.Add(Field("Повторите пароль",confirm));
        pass.Loaded+=(_,_)=>pass.Focus();
        if (!Dialog("Хранилище паролей",panel,()=>{
            if (create && (pass.Password.Length<8 || pass.Password!=confirm.Password))
                throw new InvalidDataException("Нужно минимум 8 символов и совпадение паролей.");
            vault.Unlock(list,pass.Password);
        },create?"Создать":"Открыть",460)) throw new OperationCanceledException();
    }
}
