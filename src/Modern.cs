//##/##/## Monitor Monarch ##/##/## Windows 11 Taskbar Reader ##/##/##
/////////////////////////////////////////////////////////////////////#
    //### Kaska Young
        //### 12/21/26
        //##//##//## Read & Press taskbar buttons through UI Automation ##//##//##

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Automation;

namespace MonitorMonarch
{
    //## One part of the Windows 11 taskbar // Start, Search, an app, a tray icon etc.
    class Part
    {
        public string Name, Id, Class; public Rectangle R; public object Element;
        public bool IsApp { get { return Id.StartsWith("Appid:", StringComparison.OrdinalIgnoreCase) || Class.Contains("TaskListButton"); } }
        public bool IsTray { get { return Class.StartsWith("SystemTray"); } }
        public string AppId { get { return Id.StartsWith("Appid:", StringComparison.OrdinalIgnoreCase) ? Id.Substring(6).Trim() : null; } }
    }

    //## Read the Windows 11 taskbar through UI Automation // Kept in its own file so Windows 10 never loads it
    static class ModernBar
    {
        static int busy;

        //## Collect every visible button in the background // Hand the list back when done // Skip if a read is still running
        public static void Read(IntPtr taskbar, Action<List<Part>> done)
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<Part> parts = null;
                try
                {
                    parts = new List<Part>(); var root = AutomationElement.FromHandle(taskbar);
                    var want = new CacheRequest(); foreach (var p in new[] { AutomationElement.NameProperty, AutomationElement.AutomationIdProperty, AutomationElement.ClassNameProperty, AutomationElement.BoundingRectangleProperty }) want.Add(p);
                    using (want.Activate())
                        foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)))
                        {
                            var c = e.Cached; var r = c.BoundingRectangle; if (r.IsEmpty || r.Width < 2) continue;
                            parts.Add(new Part { Name = c.Name ?? "", Id = c.AutomationId ?? "", Class = c.ClassName ?? "", R = new Rectangle((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height), Element = e });
                        }
                }
                catch (Exception e) { Log.Write("Taskbar read: " + e.Message); parts = null; }
                finally { Interlocked.Exchange(ref busy, 0); }
                if (parts != null) done(parts.OrderBy(p => p.R.X).ToList());
            });
        }

        //## Press the real button // Try Invoke first, then Toggle, then Expand
        public static void Press(object element)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var e = (AutomationElement)element; object p;
                    if (e.TryGetCurrentPattern(InvokePattern.Pattern, out p)) ((InvokePattern)p).Invoke();
                    else if (e.TryGetCurrentPattern(TogglePattern.Pattern, out p)) ((TogglePattern)p).Toggle();
                    else if (e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p)) ((ExpandCollapsePattern)p).Expand();
                }
                catch (Exception e) { Log.Write("Taskbar press: " + e.Message); }
            });
        }
    }
}
