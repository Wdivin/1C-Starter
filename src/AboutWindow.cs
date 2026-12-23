using System.Reflection;
using System.Windows.Documents;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Starter;

sealed class AboutWindow : DialogWindow
{
    const string ProjectUrl="https://github.com/Wdivin/1C-Starter";
    internal static string NoticeFile=>Path.Combine(Data,"mit-notice.seen");
    static readonly Assembly Product=typeof(AboutWindow).Assembly;
    internal static string ReadLicense()
    {
        using var stream=Product.GetManifestResourceStream("Starter.License")
            ?? throw new InvalidDataException("Текст лицензии не найден в программе.");
        using var reader=new StreamReader(stream,Encoding.UTF8);
        return reader.ReadToEnd();
    }

    // No dialog while starting in the tray. Display once per portable profile,
    // independent of the platform, user account and application version.
    internal static void RegisterFirstOpen(Main main)
    {
        if(File.Exists(NoticeFile))return;
        main.Activated+=OnActivated;
        main.ContentRendered+=OnActivated;
        void OnActivated(object? sender,EventArgs args)
        {
            main.Dispatcher.InvokeAsync(()=>{
                if(!main.IsVisible || !main.IsEnabled || main.WindowState==WindowState.Minimized ||
                    main.BlockingDialog!=null)return;
                main.Activated-=OnActivated;
                main.ContentRendered-=OnActivated;
                if(!File.Exists(NoticeFile))Run(()=>Open(main,true));
            },DispatcherPriority.ContextIdle);
        }
    }

    internal static void Open(Main main,bool first=false)
    {
        if(main.OwnedWindows.OfType<AboutWindow>().FirstOrDefault() is {} shown)
        {
            shown.Activate();
            return;
        }
        var about=new AboutWindow(main,first);
        about.ContentRendered+=(_,_)=>{
            if(File.Exists(NoticeFile))return;
            try { Atomic(NoticeFile,"MIT"); }
            catch(Exception error) when(error is IOException or UnauthorizedAccessException)
            {
                main.Status.Text="Не удалось сохранить отметку об ознакомлении. Проверьте права на папку Data.";
            }
        };
        about.Show();
    }

    AboutWindow(Main owner,bool first):base(first?"Перед началом работы":"О программе",owner,"О программе",resize:false)
    {
        Width=534;
        Height=423;
        var artwork=BitmapDecoder.Create(new Uri("pack://application:,,,/Starter;component/Starter.ico"),
            BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
        var logo=new Image{
            Width=48,Height=48,Margin=new Thickness(0,0,14,0),
            Source=artwork.Frames.MaxBy(frame=>frame.PixelWidth)
        };
        RenderOptions.SetBitmapScalingMode(logo,BitmapScalingMode.HighQuality);
        var name=new TextBlock{Text=Product.GetCustomAttribute<AssemblyProductAttribute>()!.Product,
            FontWeight=FontWeights.SemiBold,FontSize=21,Foreground=ColorOf("#173C57")};
        var author=new TextBlock{Text="by "+Product.GetCustomAttribute<AssemblyCompanyAttribute>()!.Company,
            Foreground=ColorOf("#51697D"),Margin=new Thickness(0,2,0,0)};
        var version=new TextBlock{Text="Версия "+Updates.Display(Updates.Current),FontWeight=FontWeights.SemiBold,
            HorizontalAlignment=HorizontalAlignment.Right,Foreground=ColorOf("#294E6D")};
        var project=new Hyperlink(new Run("Проект на GitHub")){NavigateUri=new Uri(ProjectUrl),
            ToolTip=ProjectUrl,Foreground=ColorOf("#166492")};
        project.RequestNavigate+=(_,e)=>{
            e.Handled=true;
            Run(()=>Process.Start(new ProcessStartInfo(ProjectUrl){UseShellExecute=true})?.Dispose());
        };
        var link=new TextBlock{Margin=new Thickness(0,5,0,0),HorizontalAlignment=HorizontalAlignment.Right};
        link.Inlines.Add(project);
        var links=Stack(version,link);
        links.VerticalAlignment=VerticalAlignment.Center;
        DockPanel.SetDock(links,Dock.Right);
        var brand=new DockPanel{Margin=new Thickness(8,4,8,14)};
        brand.Children.Add(logo);
        brand.Children.Add(links);
        brand.Children.Add(Stack(name,author));
        DockPanel.SetDock(brand,Dock.Top);

        TextBlock Paragraph(string text)=>new(){Text=text,TextWrapping=TextWrapping.Wrap,
            Margin=new Thickness(0,0,0,9),LineHeight=18};
        var caution=Paragraph("Перед восстановлением или исправлением базы создайте отдельную резервную копию и проверьте её.");
        caution.Margin=new Thickness(0);
        var terms=Stack(
            Paragraph("Стартер — независимый проект. Он не является официальным продуктом фирмы «1С»."),
            Paragraph("Программа предоставляется «как есть», без гарантий. Вы используете её на свой риск и отвечаете за сохранность данных."),
            Paragraph("В пределах, допускаемых законом, автор не несёт ответственности за работу программ 1С, потерю или повреждение баз, файлов и резервных копий, а также за другие убытки от использования стартера."),
            new Border{Child=caution,Background=ColorOf("#FFF7D9"),BorderBrush=ColorOf("#D5AC37"),
                BorderThickness=new Thickness(3,0,0,0),Padding=new Thickness(10,7,10,7)});
        var details=new ScrollViewer{Content=terms,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Padding=new Thickness(12,10,12,10),Background=Brushes.White};
        var paragraphs=ReadLicense().ReplaceLineEndings("\n").Trim().Split("\n\n");
        var license=new TextBox{Text=string.Join("\n\n",paragraphs.Select(p=>p.Replace('\n',' '))),
            IsReadOnly=true,TextWrapping=TextWrapping.Wrap,
            Background=Brushes.White,BorderThickness=new Thickness(0),Padding=new Thickness(12,10,12,10),
            Margin=new Thickness(0),VerticalContentAlignment=VerticalAlignment.Top,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var body=new DockPanel();
        body.Children.Add(brand);
        body.Children.Add(details);
        var toggle=new Button{Content="Лицензия MIT",MinWidth=116};
        var close=Btn(first?"Понятно":"Закрыть",Close);
        close.Tag="Primary";
        close.IsDefault=true;
        close.MinWidth=96;
        void ToggleLicense()
        {
            if(body.Children.Contains(details))
            {
                body.Children.Remove(details);
                body.Children.Add(license);
                toggle.Content="← Назад";
                license.ScrollToHome();
                license.Focus();
            }
            else
            {
                body.Children.Remove(license);
                body.Children.Add(details);
                toggle.Content="Лицензия MIT";
            }
        }
        toggle.Click+=(_,_)=>ToggleLicense();
        var copyright=Label(Product.GetCustomAttribute<AssemblyCopyrightAttribute>()!.Copyright);
        copyright.Foreground=ColorOf("#51697D");
        Content=WithFooter(body,Row(toggle,close),copyright);
        PreviewKeyDown+=(_,e)=>{
            if(e.Key!=Key.Escape)return;
            e.Handled=true;
            if(body.Children.Contains(license))ToggleLicense();
            else Close();
        };
    }
}
