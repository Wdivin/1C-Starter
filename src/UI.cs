namespace Starter;

static class UI
{
    public static Brush ColorOf(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    public static Window? Owner => Application.Current.Windows.OfType<Window>().LastOrDefault(x=>x.IsActive);
    public static void Tell(string text, bool error=false) => MessageBox.Show(text,"Стартер 1С",MessageBoxButton.OK,error ? MessageBoxImage.Warning : MessageBoxImage.Information);
    public static bool Ask(string text) => MessageBox.Show(text,"Стартер 1С",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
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
        var d = new Window {Title=title,Width=width,Owner=Owner,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            MaxHeight=SystemParameters.WorkArea.Height-16,MinWidth=Math.Min(width,420),MinHeight=150};
        if (height>0) d.Height=height;
        else d.SizeToContent=SizeToContent.Height;
        var apply=Btn(accept,()=>{ok(); d.DialogResult=true;});
        if(permission!=null)apply.SetBinding(UIElement.IsEnabledProperty,new System.Windows.Data.Binding("IsChecked"){Source=permission});
        apply.IsDefault=true;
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
