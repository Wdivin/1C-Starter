namespace Starter;

public partial class Main
{
    readonly ContextMenu groupMenu=new();

    static MenuItem CommandItem(string title,string key="")=>
        new(){Header=title,InputGestureText=key,Icon=MenuArt.Icon(title)};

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
            toggle.Icon=MenuArt.Icon((string)toggle.Header);
            foreach(var item in new[]{move,order,add,create,remove})
                item.Visibility=row?.StarHeader==true?Visibility.Collapsed:Visibility.Visible;
        };
    }
}
