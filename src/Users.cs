namespace Starter;

sealed class UserEditor
{
    readonly List<UserProfile> profiles;
    readonly ComboBox picker=new();
    readonly TextBox label=Input(),repository;
    readonly CheckBox windows=Check("Аутентификация Windows");
    readonly TextBox[] users=[Input(),Input(),Input()];
    readonly PasswordBox[] passwords=[new(),new(),new()];
    readonly TextBlock reminder=Label("");
    readonly Button makePrimary,remove;
    int selected,primary;
    bool filling;

    public FrameworkElement View {get;}
    readonly StackPanel direct=Stack();
    readonly TextBlock webNote=Label("Данные входа используются только тонким клиентом. В браузере войдите на странице публикации.");
    internal void SetWeb(bool web)
    {
        direct.Visibility=web?Visibility.Collapsed:Visibility.Visible;
        webNote.Visibility=web?Visibility.Visible:Visibility.Collapsed;
    }

    public UserEditor(Base b,Accounts accounts)
    {
        profiles=accounts.Profiles();
        repository=Input(b.Repository);
        var add=Btn("+",()=>{
            Capture();
            if(profiles[selected].Empty){label.Focus();return;}
            profiles.Add(new());
            Display(profiles.Count-1);
            label.Focus();
        },"Добавить пользователя");
        remove=Btn("−",()=>{
            if(!Ask("Убрать этого пользователя из настроек базы? Изменение применится после сохранения."))return;
            profiles.RemoveAt(selected);
            if(profiles.Count==0)profiles.Add(new());
            if(primary==selected)primary=0;
            else if(primary>selected)primary--;
            Display(Math.Min(selected,profiles.Count-1));
        },"Убрать пользователя");
        makePrimary=Btn("Сделать основным",()=>{
            Capture();
            primary=selected;
            Display(selected);
        });
        var buttons=Row(add,remove,makePrimary);
        DockPanel.SetDock(buttons,Dock.Right);
        var top=new DockPanel();
        top.Children.Add(buttons);top.Children.Add(picker);
        var panel=Stack(top,Field("Подпись профиля",label),windows,reminder);
        string[] sections=["1С:Предприятие","Конфигуратор","Хранилище конфигурации"];
        for(int i=0;i<3;i++)
        {
            var section=i==0?panel:direct;
            section.Children.Add(Header(sections[i]));
            if(i==2)section.Children.Add(Field("Путь для всех",repository,Browse(repository)));
            section.Children.Add(Field("Пользователь",users[i]));
            section.Children.Add(Field("Пароль",passwords[i]));
        }
        panel.Children.Add(direct);
        panel.Children.Add(webNote);
        SetWeb(b.IsWeb);
        View=panel;
        picker.SelectionChanged+=(_,_)=>{
            if(filling || picker.SelectedIndex<0)return;
            int next=picker.SelectedIndex;
            Capture();
            Display(next);
        };
        windows.Click+=(_,_)=>ToggleWindows();
        Display(0);
    }

    void ToggleWindows()
    {
        for(int i=0;i<2;i++)users[i].IsEnabled=passwords[i].IsEnabled=windows.IsChecked!=true;
    }

    void Capture()
    {
        var profile=profiles[selected];
        profile.Label=label.Text.Trim();
        profile.Windows=windows.IsChecked==true;
        int i=0;
        foreach(var login in profile.Logins)
        {
            login.Name=users[i].Text.Trim();
            login.Password=passwords[i].Password;
            if(login.Name=="" || login.Password!="")profile.Pending&=~(PasswordHint)(1<<i);
            i++;
        }
    }

    void Display(int index)
    {
        filling=true;
        selected=index;
        var profile=profiles[selected];
        picker.ItemsSource=profiles.Select((p,i)=>p.Caption+(i==primary?"  ·  основной":"")).ToArray();
        picker.SelectedIndex=selected;
        label.Text=profile.Label;
        windows.IsChecked=profile.Windows;
        ToggleWindows();
        reminder.Text="После переноса введите пароли: "+LegacyProfile.Roles(profile.Pending);
        reminder.Visibility=profile.Pending==0?Visibility.Collapsed:Visibility.Visible;
        makePrimary.IsEnabled=primary!=selected;
        int i=0;
        foreach(var login in profile.Logins)
        {
            users[i].Text=login.Name;
            passwords[i++].Password=login.Password;
        }
        filling=false;
    }

    public void Apply(Base b,Library library,Vault vault)
    {
        Capture();
        for(int i=0;i<profiles.Count;i++)
        {
            try
            {
                profiles[i].Validate();
                if(profiles.Count>1 && profiles[i].Empty)
                    throw new InvalidDataException("Заполните пустой профиль или удалите его кнопкой «−».");
                if(profiles.Take(i).Any(p=>p.Caption.Equals(profiles[i].Caption,StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("Укажите разные подписи, чтобы различать пользователей.");
            }
            catch(InvalidDataException){Display(i);throw;}
        }
        var accounts=Accounts.Pack(profiles,primary);
        b.Repository=repository.Text.Trim();
        if(profiles.Count==1 && accounts.Label=="" && accounts.Logins.All(x=>x.Name==""))
        {
            b.Cipher=null;
            b.WindowsAuth=accounts.Windows;
            b.PasswordsToEnter=accounts.Pending;
        }
        else
        {
            Unlock(vault,library);
            accounts.SaveTo(b,vault);
        }
    }
}

public partial class Main
{
    internal void ChooseUser(Base b)
    {
        var accounts=Credentials(b);
        var profiles=accounts.Profiles();
        if(b.Cipher==null)
        {
            ManageUsers(b,accounts);
            return;
        }
        var picked=SelectUser(b,profiles);
        if(picked.Manage){ManageUsers(b,accounts);return;}
        if(picked.Index<0)return;
        PrepareStart(b,()=>Accounts.StartAs(b,profiles[picked.Index],picked.Designer),()=>{
            if(!picked.Remember)return;
            var active=Accounts.Pack(profiles,picked.Index);
            Commit(copy=>active.SaveTo(copy.Bases.Single(x=>x.Id==b.Id),vault),b.Id);
        });
    }

    internal static (int Index,bool Designer,bool Remember,bool Manage) SelectUser(Base b,List<UserProfile> profiles)
    {
        var mode=b.IsWeb?Combo([WebPublication.Thin],WebPublication.Thin):
            Combo(["1С:Предприятие","Конфигуратор"],b.OpenDesigner?"Конфигуратор":"1С:Предприятие");
        mode.IsEnabled=!b.IsWeb;
        var choices=new ListBox{MinHeight=65,MaxHeight=275};
        var remember=Check("Сделать основным для следующих запусков");
        void Update()
        {
            int selected=Math.Max(0,choices.SelectedIndex);
            choices.ItemsSource=profiles.Select((p,i)=>{
                var name=mode.SelectedIndex==1?p.Designer.Name:p.Enterprise.Name;
                string login=p.Windows?"Windows":name==""?"Вход через 1С":name;
                return (i==0?"★  ":"     ")+p.Caption+(login==p.Caption?"":"   ·   "+login);
            }).ToArray();
            choices.SelectedIndex=selected;
        }
        mode.SelectionChanged+=(_,_)=>Update();
        choices.SelectionChanged+=(_,_)=>remember.IsEnabled=choices.SelectedIndex>0;
        Update();
        bool manage=false;
        var edit=Btn("Пользователи…",()=>{manage=true;Window.GetWindow(choices).DialogResult=false;});
        choices.Loaded+=(_,_)=>choices.Focus();
        choices.MouseDoubleClick+=(_,e)=>{
            if(ItemsControl.ContainerFromElement(choices,(DependencyObject)e.OriginalSource) is ListBoxItem)
                Window.GetWindow(choices).DialogResult=true;
        };
        bool launch=Dialog("Запуск от имени пользователя",
            Stack(Header(b.Name),Field("Режим",mode,width:100),choices,remember),
            ()=>{},"Запустить",530,extra:edit);
        return (launch?choices.SelectedIndex:-1,mode.SelectedIndex==1,choices.SelectedIndex>0 && remember.IsChecked==true,manage);
    }

    void ManageUsers(Base b,Accounts accounts)
    {
        var draft=Clone(list);
        var item=draft.Bases.Single(x=>x.Id==b.Id);
        var editor=new UserEditor(item,accounts);
        try
        {
            var body=new ScrollViewer{Content=editor.View,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            if(!Dialog("Пользователи · "+b.Name,body,()=>editor.Apply(item,draft,vault),width:580,height:635))return;
            Store.Save(draft);
            list=draft;
            Refresh(item.Id);
        }
        finally {if(list.Check!=draft.Check)vault.Dispose();}
    }
}
