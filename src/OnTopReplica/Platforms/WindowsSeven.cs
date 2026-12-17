using System;
using System.Windows.Forms;
using OnTopReplica.Native;
using WindowsFormsAero.Dwm;

namespace OnTopReplica.Platforms {

    class WindowsSeven : WindowsVista {

        NotificationIcon _icon;

        public override bool HasTrayIcon {
            get {
                return true;
            }
        }

        public override void PreHandleFormInit() {
            //Set Application ID
            WindowsSevenMethods.SetCurrentProcessExplicitAppUserModelID("LorenzCunoKlopfenstein.OnTopReplica.MainForm");
        }

        public override void PostHandleFormInit(MainForm form) {
            DwmManager.SetWindowFlip3dPolicy(form, WindowsFormsAero.Flip3DPolicy.ExcludeAbove);
            DwmManager.SetExcludeFromPeek(form, true);
            DwmManager.SetDisallowPeek(form, true);

            //Keep a notification icon in the tray on modern Windows
            if (_icon == null) {
                _icon = new NotificationIcon(form);
            }
        }

        public override void CloseForm(MainForm form) {
            if (_icon != null) {
                _icon.Dispose();
                _icon = null;
            }
        }

        //HideForm/IsHidden/RestoreForm are inherited from WindowsVista:
        //the form is hidden and restored from the tray notification icon.

    }

}
