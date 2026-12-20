namespace Starter;

public partial class Main
{
    readonly ContextMenu groupMenu=new();

    static MenuItem CommandItem(string title,string key="")
    {
        var (glyph,ink)=title switch
        {
            "1С:Предприятие"=>("\uE768","#25814B"),
            "Конфигуратор"=>("\uE90F","#B25B19"),
            "Выбрать пользователя…" or "Другой пользователь…"=>("\uE77B","#406C99"),
            "Разовый запуск"=>("\uE945","#357C76"),
            "С параметрами…" or "Назначить версию…"=>("\uE713","#4B7599"),
            "Добавить базу…"=>("\uE710","#248050"),
            "Создать группу…"=>("\uE8F4","#A3660A"),
            "В избранное / из избранного" or "Добавить в избранное" or "Убрать из избранного"=>("\uE735","#BA7900"),
            "Открыть каталог"=>("\uE838","#AD7918"),
            "Убрать из списка…" or "Удалить группу…"=>("\uE74D","#BA4542"),
            "Очистить кеш" or "Очистить кеш…"=>("\uE75C","#597581"),
            "Программный…"=>("\uE7F8","#447492"),
            "Пользовательский…"=>("\uE77B","#426C99"),
            "Оба…"=>("\uE74D","#AD5435"),
            "Выборочная очистка…"=>("\uE762","#447492"),
            "Резервное копирование…"=>("\uE896","#28678A"),
            "История и восстановление…"=>("\uE777","#367D7A"),
            "Создать копию базы…"=>("\uE8C8","#347292"),
            "Проверить целостность…"=>("\uE9D5","#347A61"),
            "Карточка базы…"=>("\uE946","#276FA6"),
            "Свойства информационной базы…"=>("\uE70F","#385F8A"),
            "Снять выделение"=>("\uE711","#586875"),
            "Переместить в группу…" or "Переместить группу…"=>("\uE8DE","#417598"),
            "Выше"=>("\uE74A","#326D99"),
            "Ниже"=>("\uE74B","#326D99"),
            "По имени А → Я"=>("\uE74B","#537A8F"),
            "По имени Я → А"=>("\uE74A","#537A8F"),
            "Свернуть" or "Развернуть"=>("\uE70D","#567083"),
            _=>("\uE8CB","#54748A")
        };
        return new MenuItem{Header=title,InputGestureText=key,Icon=new TextBlock{
            FontFamily=new FontFamily("Segoe MDL2 Assets"),Text=glyph,FontSize=14,
            Foreground=ColorOf(ink),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
    }

    static MenuItem AddAction(ItemsControl parent,string title,Action action,string key="")
    {
        var item=CommandItem(title,key);
        item.Click+=(_,_)=>Run(action);
        parent.Items.Add(item);
        return item;
    }

    MenuItem OrderMenu(bool inside=false)
    {
        var menu=CommandItem(inside?"Сортировать внутри группы":"Порядок на этом уровне");
        if(!inside)
        {
            AddAction(menu,"Выше",()=>OrderLevel(-1),"Alt+↑");
            AddAction(menu,"Ниже",()=>OrderLevel(1),"Alt+↓");
            menu.Items.Add(new Separator());
        }
        AddAction(menu,"По имени А → Я",()=>OrderLevel(descending:false,inside:inside));
        AddAction(menu,"По имени Я → А",()=>OrderLevel(descending:true,inside:inside));
        return menu;
    }

    void InitGroupMenu()
    {
        var toggle=AddAction(groupMenu,"Свернуть",Open);
        var move=AddAction(groupMenu,"Переместить группу…",ChooseGroupDestination,"Ctrl+G");
        var order=OrderMenu();
        groupMenu.Items.Add(order);
        groupMenu.Items.Add(OrderMenu(true));
        var add=AddAction(groupMenu,"Добавить базу…",()=>Edit(true),"Ins");
        var create=AddAction(groupMenu,"Создать группу…",AddGroup);
        var remove=AddAction(groupMenu,"Удалить группу…",Remove,"Del");
        groupMenu.Opened+=(_,_)=>{
            var row=TreeRow;
            toggle.Header=row?.Closed==true?"Развернуть":"Свернуть";
            foreach(var item in new[]{move,order,add,create,remove})
                item.Visibility=row?.StarHeader==true?Visibility.Collapsed:Visibility.Visible;
        };
    }
}
