namespace Starter;

public partial class Main
{
    void LaunchOnce(bool loginOnly)
    {
        var original=Current;
        var b=Clone(original);
        var mode=b.IsWeb?Combo([WebPublication.Thin],WebPublication.Thin):
            Combo(["1С:Предприятие","Конфигуратор"],b.OpenDesigner?"Конфигуратор":"1С:Предприятие");
        mode.IsEnabled=!b.IsWeb;
        var bits=Combo(["Авто","x64","x86"],b.Bits);
        var version=new VersionPicker(b.Version,bits);
        var client=Combo(["Авто","Тонкий клиент","Толстый клиент","Толстый клиент (ОП)","Толстый клиент (УП)"],b.Client);
        var useExe=Check("Использовать EXE из свойств базы",b.Platform!="");
        useExe.ToolTip=b.Platform;
        if(b.Platform=="")useExe.Visibility=Visibility.Collapsed;
        var options=Input(b.Options);
        var epf=Input(b.Processing);
        var admin=Check("Запустить от имени администратора");
        var auth=Combo(["Из свойств базы","Другой пользователь","Windows","Запросить в 1С"],loginOnly?"Другой пользователь":"Из свойств базы");
        var user=Input();
        var password=new PasswordBox();
        var login=Stack(Field("Пользователь",user),Field("Пароль",password));
        var extra=Stack(Field("Версия платформы",version),Field("Разрядность",bits),useExe,
            Field("Клиент",client),Field("Доп. параметры",options,Btn("…",()=>Parameters.Edit(options),"Конструктор параметров")),
            Field("Обработка",epf,Browse(epf,"Обработки и отчёты|*.epf;*.erf")),admin);
        if(loginOnly)extra.Visibility=Visibility.Collapsed;
        if(b.IsWeb)
        {
            client.SelectedItem=WebPublication.Thin;
            ((FrameworkElement)client.Parent).Visibility=((FrameworkElement)epf.Parent).Visibility=Visibility.Collapsed;
        }
        void Toggle()
        {
            login.Visibility=auth.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;
            version.IsEnabled=bits.IsEnabled=useExe.IsChecked!=true;
            client.IsEnabled=mode.SelectedIndex==0 && useExe.IsChecked!=true;
            ((FrameworkElement)epf.Parent).IsEnabled=mode.SelectedIndex==0;
        }
        Toggle();
        useExe.Click+=(_,_)=>Toggle();
        auth.SelectionChanged+=(_,_)=>Toggle();
        mode.SelectionChanged+=(_,_)=>Toggle();
        if(loginOnly)user.Loaded+=(_,_)=>user.Focus();
        var body=Stack(Header(original.Name),Field("Режим",mode),extra,Field("Вход",auth),login,
            Label("Настройки и данные входа действуют только для этого запуска."));
        if(!Dialog("Разовый запуск",new ScrollViewer{Content=body,MaxHeight=Math.Max(220,SystemParameters.WorkArea.Height-150),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto},()=>{
            if(auth.SelectedIndex==1 && string.IsNullOrWhiteSpace(user.Text))throw new InvalidOperationException("Введите имя пользователя.");
            b.Version=version.Text.Trim();b.Bits=bits.Text;b.Client=client.Text;
            if(useExe.IsChecked!=true)b.Platform="";
            b.Options=options.Text.Trim();b.Processing=epf.Text.Trim();
            b.Validate();
        },"Запустить",585))return;

        bool designer=mode.SelectedIndex==1;
        var credentials=auth.SelectedIndex==0 || (designer && b.Repository!="") ? Credentials(original):new Accounts();
        var sessionLogin=new Login{Name=user.Text.Trim(),Password=password.Password};
        int kind=auth.SelectedIndex;
        bool elevated=admin.IsChecked==true;
        PrepareStart(original,()=>BuildOnce(b,credentials,designer,kind,sessionLogin,elevated));
    }

    internal static ProcessStartInfo BuildOnce(Base settings,Accounts stored,bool designer,int auth,Login overrideLogin,bool admin)
    {
        var b=Clone(settings);
        var credentials=new Accounts{Enterprise=stored.Enterprise,Designer=stored.Designer,Repository=stored.Repository};
        if(auth!=0)
        {
            b.WindowsAuth=auth==2;
            var once=auth==1 ? overrideLogin : new Login();
            if(designer)credentials.Designer=once;else credentials.Enterprise=once;
        }
        var info=Launch.Build(b,credentials,designer);
        if(auth==3)info.ArgumentList.Add("/WA-");
        if(admin){info.UseShellExecute=true;info.Verb="runas";}
        return info;
    }
}
