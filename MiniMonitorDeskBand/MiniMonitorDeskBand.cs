using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CSDeskBand;

namespace MiniMonitorDeskBand
{
    [ComVisible(true)]
    [Guid("B9A8C3F0-2B7A-4C6D-9E31-6A3C2D7F4E80")]
    [CSDeskBandRegistration(Name = "MiniMonitor", ShowDeskBand = true)]
    public class MiniMonitorDeskBand : CSDeskBandWin
    {
        readonly MiniMonitorStatusControl content = new MiniMonitorStatusControl();

        public MiniMonitorDeskBand()
        {
            Options.MinHorizontalSize = new DeskBandSize(210, 40);
            Options.HorizontalSize = new DeskBandSize(210, 40);
            Options.MaxHorizontalHeight = 40;
            Options.HeightCanChange = false;
            Options.IsFixed = true;
            Options.ShowTitle = false;
        }

        protected override Control Control { get { return content; } }
    }
}


