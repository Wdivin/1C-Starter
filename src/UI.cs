namespace Starter;

static class UI
{
    public static Brush ColorOf(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    public static Window? Owner => Application.Current?.Windows.OfType<Window>().LastOrDefault(x=>x.IsActive);
    public static void Tell(string text, bool error=false) =>
        Notice(text,error?"Ошибка":"Стартер 1С",null,error);
    public static bool Ask(string text,string accept="Да",string title="Подтверждение",bool danger=false,Window? owner=null)=>
        Notice(text,title,accept,danger,owner);

    static bool Notice(string text,string title,string? accept,bool warning,Window? parent=null)
    {
        var owner=parent??Owner;
        var window=new Window{Title=title,Owner=owner,Width=Math.Min(460,SystemParameters.WorkArea.Width-20),
            FontFamily=new FontFamily("Segoe UI"),FontSize=13,SizeToContent=SizeToContent.Height,
            ResizeMode=ResizeMode.NoResize,ShowInTaskbar=owner==null,Background=Brushes.White,
            WindowStartupLocation=owner==null?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner};
        var accent=ColorOf(warning?"#B34932":"#206391");
        var symbol=new TextBlock{Text=warning?"\uE7BA":accept!=null?"\uE9CE":"\uE946",
            FontSize=22,FontFamily=new FontFamily("Segoe MDL2 Assets"),Foreground=accent,Margin=new Thickness(0,1,12,0)};
        var copy=new TextBox{Text=text,TextWrapping=TextWrapping.Wrap,IsReadOnly=true,BorderThickness=new Thickness(0),
            Background=Brushes.Transparent,Padding=new Thickness(0),Margin=new Thickness(0),IsTabStop=false,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=SystemParameters.WorkArea.Height*0.55};
        var message=new DockPanel{Margin=new Thickness(18,19,18,18)};
        message.Children.Add(symbol);
        message.Children.Add(copy);
        var dismiss=Btn(accept==null?"ОК":accept=="Да"?"Нет":"Отмена",()=>window.DialogResult=accept==null);
        dismiss.IsCancel=true;
        dismiss.IsDefault=accept==null;
        dismiss.MinWidth=92;
        var actions=Row();
        actions.HorizontalAlignment=HorizontalAlignment.Right;
        if(accept!=null)
        {
            var yes=Btn(accept,()=>window.DialogResult=true);
            yes.MinWidth=96;
            yes.Tag=warning?"Danger":"Primary";
            actions.Children.Add(yes);
        }
        actions.Children.Add(dismiss);
        var footer=new Border{Background=ColorOf("#F5F7F9"),BorderBrush=ColorOf("#E2E7EB"),
            BorderThickness=new Thickness(0,1,0,0),Padding=new Thickness(10,8,10,8),Child=actions};
        window.Content=Stack(message,footer);
        window.Loaded+=(_,_)=>dismiss.Focus();
        return window.ShowDialog()==true;
    }
    public static async void Guard(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Tell(ex.Message,true); }
    }
    public static void Run(Action action) => Guard(()=>{action(); return Task.CompletedTask;});
    public static TextBlock Label(string text) => new() {Text=text,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,3,4,3)};
    public static TextBlock Header(string text) => new() {Text=text,Foreground=ColorOf("#196493"),FontWeight=FontWeights.SemiBold,Margin=new Thickness(4,10,0,6)};
    public static TextBox Input(string value="") => new(){Text=value};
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
    public static string? FolderDialog(string title="Выберите папку")
    {
        var d=new OpenFolderDialog{Title=title};
        return d.ShowDialog()==true ? d.FolderName : null;
    }
    public static string? FileDialog(string filter,string dir="")
    {
        var d=new OpenFileDialog{Filter=filter,InitialDirectory=dir};
        return d.ShowDialog()==true ? d.FileName : null;
    }
    public static Button Browse(TextBox t,string? filter=null) => Btn("…",()=> t.Text=(filter==null?FolderDialog():FileDialog(filter))??t.Text,"Обзор");
    public static bool Dialog(string title,FrameworkElement body,Action ok,string accept="Сохранить",double width=520,double height=0,Button? extra=null,CheckBox? permission=null)
    {
        var d = new Window {Title=title,Width=width,Owner=Owner,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=ColorOf("#F7F9FB"),
            MaxHeight=SystemParameters.WorkArea.Height-16,MinWidth=Math.Min(width,420),MinHeight=150};
        if (height>0) d.Height=height;
        else d.SizeToContent=SizeToContent.Height;
        var apply=Btn(accept,()=>{ok(); d.DialogResult=true;});
        if(permission!=null)apply.SetBinding(UIElement.IsEnabledProperty,new System.Windows.Data.Binding("IsChecked"){Source=permission});
        apply.IsDefault=true;
        apply.Tag="Primary";
        var cancel=Btn("Закрыть",()=>d.DialogResult=false);
        cancel.IsCancel=true;
        cancel.MinWidth=apply.MinWidth=96;
        var buttons=Row(apply,cancel);
        buttons.HorizontalAlignment=HorizontalAlignment.Right;
        var foot=new DockPanel{Margin=new Thickness(0,9,0,0)};
        if(extra!=null) foot.Children.Add(extra);
        foot.Children.Add(buttons);
        DockPanel.SetDock(foot,Dock.Bottom);
        var panel=new DockPanel{Margin=new Thickness(10)};
        panel.Children.Add(foot);
        panel.Children.Add(body);
        d.Content=panel;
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
