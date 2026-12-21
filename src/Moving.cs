namespace Starter;

public partial class Main
{
    internal static void MoveBase(Library data,Guid id,string destination)
    {
        var b=data.Bases.Single(x=>x.Id==id);
        if(destination.Length>0 && !data.Groups.Concat(data.Bases.Select(x=>x.Group)).Any(g=>
            g.Equals(destination,StringComparison.OrdinalIgnoreCase) || g.StartsWith(destination+"\\",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Группа больше не существует.");
        if(b.Group!="" && !data.Groups.Contains(b.Group,StringComparer.OrdinalIgnoreCase))
            data.Groups.Add(b.Group);
        b.Group=destination;
        TreeLayout.Reveal(data,destination);
    }

    internal void MoveInTree(Guid id,string destination)
    {
        if(list.Bases.Single(x=>x.Id==id).Group.Equals(destination,StringComparison.OrdinalIgnoreCase))return;
        Commit(data=>MoveBase(data,id,destination),id);
    }

    Action? cancelMove;
    sealed record DropTarget(string Parent,Entry? Anchor=null,bool After=false,bool Stars=false);

    void InitMoving()
    {
        Entry? pressed=null;
        Point origin=default;
        ListViewItem? highlight=null;
        long lastScroll=0;
        var idle=RootDrop.Background;
        var active=ColorOf("#CBE8FA");
        void Mark(ListViewItem? row,bool root=false,string style="Drop")
        {
            if(highlight!=null)highlight.Tag=null;
            highlight=row;
            if(row!=null)row.Tag=style;
            RootDrop.Background=root?active:idle;
        }
        void ResetMove()
        {
            pressed=null;
            cancelMove=null;
            Mark(null);
            RootDrop.Visibility=Visibility.Collapsed;
            Bases.ClearValue(CursorProperty);
            if(Bases.IsMouseCaptured)Bases.ReleaseMouseCapture();
            ShowAddress();
        }
        bool Moved(Point p)=>Math.Abs(p.X-origin.X)>=SystemParameters.MinimumHorizontalDragDistance ||
                            Math.Abs(p.Y-origin.Y)>=SystemParameters.MinimumVerticalDragDistance;

        DropTarget? Destination(Point p,bool scrolling)
        {
            bool inside=p.X>=0 && p.X<Bases.ActualWidth && p.Y>=0 && p.Y<Bases.ActualHeight;
            bool root=inside && p.Y<29;
            var hit=inside && !root?VisualTreeHelper.HitTest(Bases,p)?.VisualHit:null;
            var row=hit==null?null:ItemsControl.ContainerFromElement(Bases,hit) as ListViewItem;
            DropTarget? drop=root?new(""):null;
            if(row?.Content is Entry target && pressed!=null && target.RowKey!=pressed.RowKey)
            {
                double y=Bases.TranslatePoint(p,row).Y;
                if(target.Item==null && (Multiple || target.StarHeader || y>=6 && y<row.ActualHeight-6))
                    drop=new(target.Group,Stars:target.StarHeader);
                else if(!Multiple)drop=new(target.Parent,target,y>=row.ActualHeight/2,target.StarredSection);
            }
            if(drop!=null && pressed!=null)
            {
                if(pressed.Item==null && (drop.Stars || TreeLayout.Inside(drop.Parent,pressed.Group)))drop=null;
                else if(drop.Stars && Multiple)drop=null;
                else if(drop.Anchor==null && !drop.Stars && !pressed.StarredSection &&
                    (Multiple?Picked().All(b=>b.Group.Equals(drop.Parent,StringComparison.OrdinalIgnoreCase)):
                    pressed.Parent.Equals(drop.Parent,StringComparison.OrdinalIgnoreCase)))drop=null;
            }
            Mark(drop!=null?row:null,root && drop!=null,drop?.Anchor==null?"Drop":drop.After?"After":"Before");
            if(scrolling && row!=null && Environment.TickCount64-lastScroll>220)
            {
                int step=p.Y<42?-1:p.Y>Bases.ActualHeight-19?1:0;
                int index=Bases.ItemContainerGenerator.IndexFromContainer(row)+step;
                if(step!=0 && index>=0 && index<Bases.Items.Count)
                {
                    lastScroll=Environment.TickCount64;
                    Mark(null);
                    Bases.ScrollIntoView(Bases.Items[index]);
                }
            }
            return drop;
        }

        // Keep selection on the source instead of allowing ListView to select rows under the pointer.
        Bases.PreviewMouseDown+=(_,e)=>{
            if(e.ChangedButton!=MouseButton.Left || AtRow(e) is not {Content:Entry entry} row)return;
            if(entry.Item==null && IsArrow(e))
            {
                e.Handled=true;
                if(e.ClickCount==1)Run(()=>{Bases.Focus();ToggleGroup(entry);});
                return;
            }
            if(e.ClickCount!=1 || entry.StarHeader)return;
            bool ctrl=Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            if(entry.Item!=null && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                SelectRange(entry,ctrl);
                row.Focus();e.Handled=true;return;
            }
            rangeStart=entry.RowKey;
            if(ctrl && entry.Item!=null)
            {
                row.IsSelected=!row.IsSelected;
                row.Focus();e.Handled=true;return;
            }
            if(!InTree)return;
            origin=e.GetPosition(Bases);
            if(!row.IsSelected)Bases.SelectedItem=entry;
            row.Focus();
            if(!Bases.CaptureMouse())return;
            pressed=entry;
            cancelMove=ResetMove;
            e.Handled=true;
        };
        Bases.LostMouseCapture+=(_,_)=>{if(pressed!=null)ResetMove();};
        Bases.PreviewMouseMove+=(_,e)=>{
            if(pressed==null)return;
            if(e.LeftButton!=MouseButtonState.Pressed){ResetMove();return;}
            var point=e.GetPosition(Bases);
            if(!Moved(point) && RootDrop.Visibility!=Visibility.Visible)return;
            RootDrop.Visibility=Visibility.Visible;
            var dest=Destination(point,true);
            Bases.Cursor=dest==null?Cursors.No:Cursors.SizeAll;
            Status.Text=dest==null?"Перетащите на группу или между строками":
                dest.Anchor!=null?(dest.After?"После «":"Перед «")+dest.Anchor.Name+"»":
                dest.Stars?"Добавить в избранное":"Перенести в "+(dest.Parent==""?"корень списка":"«"+dest.Parent+"»");
            e.Handled=true;
        };
        Bases.PreviewMouseUp+=(_,e)=>{
            if(pressed is not {} source || e.ChangedButton!=MouseButton.Left)return;
            e.Handled=true;
            var point=e.GetPosition(Bases);
            var destination=Moved(point)?Destination(point,false):null;
            ResetMove();
            if(destination!=null && Multiple)Run(()=>MoveMany(Picked(),destination.Parent));
            else if(destination!=null && ReferenceEquals(Bases.SelectedItem,source))
                Run(()=>Place(source,destination.Parent,destination.Anchor,destination.After,destination.Stars));
            else if(!Moved(point) && Multiple && source.Item!=null)SetSelection([source.Item.Id],[source]);
        };
    }
}
