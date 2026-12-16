// (not in pbrt-v4) magiview2/ViewBase.cs
//
// What every page of the window has in common: it is a grid that fills the space under the command bar, and it is told when the active render
// changes, when there is a new image, and every tenth of a second.

using System;
using System.Windows.Controls;

namespace magiview2
{
    // ViewBase Definition
    public abstract class ViewBase : Grid
    {
        protected MainWindow Owner;

        // The panes of the page (null where it has none)
        public PaneLayout Panes;

        protected ViewBase(MainWindow owner)
        {
            Owner = owner;
        }

        // The viewport that the toolbar and the zoom of the status bar act on (null where the page has none)
        public virtual Viewport ActiveViewport
        {
            get { return null; }
        }

        // Whether the toolbar of the window is shown on the page
        public virtual bool HasTools
        {
            get { return false; }
        }

        // A tool of the toolbar was chosen
        public virtual void UseTool(ViewTool tool)
        {
            Viewport surface = ActiveViewport;
            if (surface != null)
            {
                surface.Tool = tool;
                surface.ToolChanged();
            }
        }

        // The render that the window is on has changed (or its setup or state did)
        public virtual void DocumentChanged()
        {
        }

        // There is a new image (the pipeline has made the picture of it)
        public virtual void ImageChanged()
        {
        }

        // Every tenth of a second, for the numbers that change as the render goes
        public virtual void Tick()
        {
        }

        // The page is shown
        public virtual void Shown()
        {
        }
    }
}
