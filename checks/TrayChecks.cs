using System.IO;
using System.Windows;
using System.Windows.Threading;
using Starter;
using static Starter.Paths;
using Forms=System.Windows.Forms;

static class TrayChecks
{
    static void Check(bool condition,string description)
    {
        if(!condition)throw new InvalidOperationException(description);
        Console.WriteLine("OK  "+description);
    }

    static void Render(Forms.ContextMenuStrip menu,string name)
    {
        menu.Show(new System.Drawing.Point(40,40));
        try
        {
            menu.PerformLayout();
            using var bmp=new System.Drawing.Bitmap(menu.Width,menu.Height);
            menu.DrawToBitmap(bmp,new System.Drawing.Rectangle(0,0,bmp.Width,bmp.Height));
            bmp.Save(Path.Combine(AppContext.BaseDirectory,name+".png"),System.Drawing.Imaging.ImageFormat.Png);
        }
        finally {menu.Close();}
    }

    public static void Run()
    {
        Updates.Source="";
        Schedules.TestDirectory=Full("schedule");
        var app=new Application{Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
        var data=new Library();
        var main=new Main(data);
        main.OpenAtStartup(StartMode.Tray);
        var menu=main.RebuildTray();
        Forms.ToolStripMenuItem[] Commands()=>menu.Items.OfType<Forms.ToolStripMenuItem>().ToArray();
        Forms.ToolStripLabel[] Headings()=>menu.Items.OfType<Forms.ToolStripLabel>().ToArray();
        Check(Headings().Length==0 && Commands().Select(i=>i.Text).SequenceEqual(new[]{"Открыть стартер","Настройки…","Выход"}),
            "no empty sections");
        string[] names=["Бухгалтерия","Зарплата","Торговля","Склад","Касса","Закупки","Логистика","Отчёты","Розница",
            "Финансы","Управление","Архив","Обмен","Производство","Бухгалтерия","Сервис","Договоры","Заявки","Планирование",
            "Север & Юг","Доставка","Проекты","Оперативный учёт"];
        var now=DateTime.Now;
        for(int i=0;i<names.Length;i++)
        {
            data.Bases.Add(new Base{
                Name=names[i],Group=i<13?"Центр":"Филиал",Favorite=i<13,
                LastUsed=i>8?now.AddMinutes(i-25):null,
                Remote=i%3!=0,Server="demo.invalid",Catalog="sample"+i,Folder=@"Demo\"+i,
                Version=i%2==0?"8.3":"8.5",Kind=i==0?BaseKind.Production:i==17?BaseKind.Test:BaseKind.Unspecified});
        }
        int[] order=[0,2,1,3,8,10,4,6,9,5,7,12,11];
        TreeLayout.SaveOrder(data,order.Select(i=>new Entry(data.Bases[i],data.Bases[i].Group,0,StarredSection:true)));
        Store.Save(data);
        Console.WriteLine("Tray fixture "+Store.FileName);
        main.RebuildTray();
        var sections=Headings();
        Check(sections.Length==2 && sections.All(h=>!h.CanSelect && h.Image!=null),"non-selectable headings with icons");
        var rows=Commands().Where(i=>i.Tag is Guid).ToArray();
        Check(rows.Length==20 && rows.Take(10).Select(i=>(Guid)i.Tag!).SequenceEqual(order.Take(10).Select(i=>data.Bases[i].Id)),
            "first ten favorites in manual order");
        Check(rows.Skip(10).Select(i=>(Guid)i.Tag!).SequenceEqual(data.Bases.AsEnumerable().Reverse().Take(10).Select(b=>b.Id)),
            "ten most recent in descending order");
        Check(rows.All(i=>i.DropDownItems.Count==2 && i.DropDownItems[0].Text=="1С:Предприятие" &&
            i.DropDownItems[1].Text=="Конфигуратор" && i.Image!=null),"direct base rows with both launch modes");
        Check(rows[0].Text!.Contains("Центр") && rows[0].Text!.StartsWith("[Р]") &&
            rows.Any(i=>i.Text!.Contains("Филиал")) && rows.Any(i=>i.Text!.Contains("&&")) &&
            rows.Any(i=>i.Text!.StartsWith("[Т]")),"group disambiguation, ampersands and purpose markers");
        Render(menu,"tray-preview");
        data.Bases[0].LastUsed=now;
        data.Bases[0].Cipher="test";
        main.RebuildTray();
        rows=Commands().Where(i=>i.Tag is Guid).ToArray();
        Check(Equals(rows[0].Tag,rows[10].Tag) && rows[0].DropDownItems.Count==3 && rows[10].DropDownItems[2].Text=="Выбрать пользователя…",
            "same base in both lists, profile choice preserved");
        data.Bases[0].Cipher=null;
        foreach(var b in data.Bases)b.Favorite=false;
        main.RebuildTray();
        Check(Headings().Single().Text=="НЕДАВНИЕ" && Commands().Length==13,"recent section alone");
        bool settings=false;
        Commands()[^2].PerformClick();
        var frame=new DispatcherFrame();
        main.Dispatcher.InvokeAsync(()=>{
            var dialog=app.Windows.OfType<Window>().SingleOrDefault(x=>x.Title=="Настройки");
            settings=dialog!=null;
            dialog?.Close();
            frame.Continue=false;
        },DispatcherPriority.ApplicationIdle);
        Dispatcher.PushFrame(frame);
        Check(settings,"settings open from tray");
        main.Close();
        main.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        Check(!main.IsVisible && main.TrayVisible,"window close keeps tray available");
        Commands().Last().PerformClick();
        main.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        Check(!main.TrayVisible,"Exit from tray closes the hidden window");
        app.Shutdown();
    }
}
