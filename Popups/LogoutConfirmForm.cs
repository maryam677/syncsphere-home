using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WinFormsApp2.Popups
{
    public partial class LogoutConfirmForm : Form
    {
        public LogoutConfirmForm()
        {
            InitializeComponent();
            CancelButton = btnCancel;
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this, popup: true);
        }

       
    }
}
