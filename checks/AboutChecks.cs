using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using Starter;
using static Starter.Paths;

static class AboutChecks
{
    static void Check(bool ok,string message)
    {
        if(!ok)throw new Exception(message);
        Console.WriteLine("OK  "+message);
    }

    public static void Resources()
    {
        var path=Path.GetFullPath(@"..\..\..\..\LICENSE",AppContext.BaseDirectory);
        var notice=AboutWindow.ReadLicense();
        Check(notice==File.ReadAllText(path) && notice.Contains("Copyright (c) 2026 Wdivin") &&
            notice.Contains("MIT License") && notice.Contains("WITHOUT WARRANTY"),"full embedded MIT equals LICENSE");
        var meta=FileVersionInfo.GetVersionInfo(typeof(Main).Assembly.Location);
        Check(meta.CompanyName=="Wdivin" && meta.ProductName=="Стартер 1С" && meta.LegalCopyright=="© 2026 Wdivin",
            "assembly author and product details");
    }

    public static void Run()
    {
        Resources();
        Updates.Source="";
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown,Resources=new ResourceDictionary{
            Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
        GuideWindow.Register();
        void Pump()=>app.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        void Wait(Func<bool> condition)
        {
            var timer=Stopwatch.StartNew();
            while(!condition())
            {
                if(timer.ElapsedMilliseconds>5000)throw new Exception("Window did not reach expected state");
                Pump();
                Thread.Sleep(15);
            }
        }
        var main=new Main(new Library());
        AboutWindow.RegisterFirstOpen(main);
        main.OpenAtStartup(StartMode.Tray);
        Pump();
        Check(!main.IsVisible && main.OwnedWindows.Count==0 && !File.Exists(AboutWindow.NoticeFile),"tray startup stays hidden");
        main.ShowFromTray();
        Wait(()=>File.Exists(AboutWindow.NoticeFile));
        var first=main.OwnedWindows.OfType<AboutWindow>().Single();
        Check(first.IsVisible && first.Title=="Перед началом работы" && main.IsEnabled && main.BlockingDialog==null,"notice appears on first display without blocking");
        DialogChecks.Render(first,"first-notice");
        first.Close();
        main.ExitApplication();
        Pump();
        main=new Main(new Library());
        AboutWindow.RegisterFirstOpen(main);
        main.OpenAtStartup(StartMode.Normal);
        Pump();
        Check(main.OwnedWindows.Count==0,"no notice on restart");
        var command=main.Menus.Items.OfType<MenuItem>().Single(x=>x.Header as string=="Справка").Items
            .OfType<MenuItem>().Single(x=>x.Header as string=="О программе");
        void Open()=>command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Open();
        Pump();
        Open();
        var about=main.OwnedWindows.OfType<AboutWindow>().Single();
        Check(about.Title=="О программе" && about.IsVisible && command.Icon!=null,"menu, icon, only one about window");
        DialogChecks.Render(about,"about");
        var shell=(DockPanel)about.Content;
        var panel=(DockPanel)shell.Children[1];
        Check(panel.Children.OfType<ScrollViewer>().Single().ScrollableHeight==0,"full notice fits the window");
        var brand=(DockPanel)panel.Children[0];
        Check(brand.Children.OfType<Image>().Single().Source.Width>=48,"full-size icon");
        var project=brand.Children.OfType<StackPanel>().SelectMany(p=>p.Children.OfType<TextBlock>())
            .SelectMany(t=>t.Inlines.OfType<Hyperlink>()).Single();
        Check(project.NavigateUri.AbsoluteUri=="https://github.com/Wdivin/1C-Starter","project link");
        var buttons=((DockPanel)((Border)shell.Children[0]).Child).Children.OfType<StackPanel>().Single();
        var toggle=buttons.Children.OfType<Button>().Single(x=>!x.IsDefault);
        void Toggle()=>toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Toggle();
        Pump();
        DialogChecks.Render(about,"about-license");
        var text=panel.Children.OfType<TextBox>().Single();
        Check(text.IsReadOnly && text.Text.Contains("Copyright (c) 2026 Wdivin") && text.Text.Contains("SOFTWARE."),"offline license");
        text.ScrollToEnd();
        Pump();
        Check(text.VerticalOffset>0 && text.VerticalOffset+text.ViewportHeight>=text.ExtentHeight-1,"last license line reachable");
        Toggle();
        Pump();
        Check(panel.Children.OfType<ScrollViewer>().Single().IsVisible,"back to about");
        GuideWindow.Open(about);
        var guide=about.OwnedWindows.OfType<GuideWindow>().Single();
        Check(guide.Navigation.SelectedItem is HelpTopic {Title:"Автор и лицензия"},"F1 opens license topic");
        DialogChecks.Render(guide,"about-guide");
        guide.Close();
        main.Close();
        Pump();
        Check(!about.IsVisible && !main.IsVisible && main.TrayVisible,"about does not obstruct hiding to tray");
        main.ShowFromTray();
        Pump();
        Check(main.IsVisible && main.OwnedWindows.Count==0,"no repeated notice on restore");
        main.ExitApplication();
        Root=Directory.CreateDirectory(Full("second")).FullName;
        Schedules.TestDirectory=Full("schedule");
        Updates.Source="";
        var fresh=new Main(new Library());
        AboutWindow.RegisterFirstOpen(fresh);
        fresh.OpenAtStartup(StartMode.Normal);
        Wait(()=>File.Exists(AboutWindow.NoticeFile));
        var second=fresh.OwnedWindows.OfType<AboutWindow>().Single();
        Check(second.IsVisible,"new portable profile gets its own notice");
        var bar=(DockPanel)((Border)((DockPanel)second.Content).Children[0]).Child;
        var done=bar.Children.OfType<StackPanel>().Single().Children.OfType<Button>().Single(b=>b.IsDefault);
        done.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Check(!second.IsVisible && fresh.IsVisible,"acknowledging keeps starter open");
        fresh.ExitApplication();
        app.Shutdown();
    }
}
