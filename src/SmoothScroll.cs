using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NetScope
{
    // VirtualizingStackPanel stays in charge of layout. Subscribe only for
    // the short duration of a wheel gesture, never while the list is idle.
    sealed class SmoothScroll
    {
        readonly ListBox list;
        ScrollViewer viewer;
        double start,target,lastFrame;
        bool moving;
        readonly Stopwatch elapsed=new Stopwatch();

        public SmoothScroll(ListBox list)
        {
            this.list=list;
            list.PreviewMouseWheel+=Wheel;
            list.PreviewMouseDown+=delegate { Stop(); };
            list.PreviewKeyDown+=delegate { Stop(); };
            list.IsVisibleChanged+=delegate { if(!list.IsVisible) Stop(); };
            list.Unloaded+=delegate { Stop(); viewer=null; };
        }

        static ScrollViewer FindViewer(DependencyObject owner)
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(owner);i++)
            {
                var child=VisualTreeHelper.GetChild(owner,i);
                var result=child as ScrollViewer ?? FindViewer(child);
                if(result!=null) return result;
            }
            return null;
        }

        void Wheel(object sender,MouseWheelEventArgs e)
        {
            if(Keyboard.Modifiers!=ModifierKeys.None || e.Delta==0) return;
            if(viewer==null) viewer=FindViewer(list);
            if(viewer==null || viewer.ScrollableHeight<=0) return;
            int lines=SystemParameters.WheelScrollLines;
            double page=Math.Max(1,viewer.ViewportHeight-16);
            double step=lines<0 ? page : Math.Min(page,lines*32.0);
            double delta=-e.Delta/120.0*step;
            start=viewer.VerticalOffset;
            if(!moving || (target-start)*delta<0) target=start;
            target=Math.Max(0,Math.Min(viewer.ScrollableHeight,target+delta));
            e.Handled=true;
            if(!SystemParameters.ClientAreaAnimation || Math.Abs(target-start)<1)
            {
                Stop();
                viewer.ScrollToVerticalOffset(target);
                return;
            }
            lastFrame=-8;
            elapsed.Restart();
            if(moving) return;
            moving=true;
            CompositionTarget.Rendering+=Frame;
        }

        void Frame(object sender,EventArgs e)
        {
            double ms=elapsed.Elapsed.TotalMilliseconds;
            if(ms-lastFrame<8 && ms<145) return;
            lastFrame=ms;
            double t=Math.Min(1,ms/145);
            double remaining=1-t;
            viewer.ScrollToVerticalOffset(target+(start-target)*remaining*remaining*remaining);
            if(t>=1) Stop();
        }

        public void Stop()
        {
            if(!moving) return;
            moving=false;
            CompositionTarget.Rendering-=Frame;
            elapsed.Reset();
        }
    }
}
