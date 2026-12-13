
using System;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace WinFormsApp2.Popups
{
    public partial class RoutineDetailsForm : Form
    {
        private int routineID;

        private FlowLayoutPanel? actionsContainer;

        private bool hasChanges = false;


        // ==========================================
        // CONSTRUCTORS
        // ==========================================

        public RoutineDetailsForm()
        {
            InitializeComponent();
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this, popup: true);

            btnEdit.Enabled = false;

            btnEdit.Click -= BtnEdit_Click;

            btnEdit.Click += BtnEdit_Click;
        }


        public RoutineDetailsForm(int id)
            : this()
        {
            routineID = id;

            StartPosition =
                FormStartPosition.CenterParent;

            btnCancel.Text = "Cancel";

            btnCancel.DialogResult =
                DialogResult.Cancel;

            CancelButton = btnCancel;

            btnEdit.Visible = true;

            dtpStartTime.Enabled = false;

            cmbRepeat.Enabled = false;

            LoadRoutineDetails();
        }


        // ==========================================
        // LOAD ROUTINE DETAILS
        // ==========================================

        private void LoadRoutineDetails()
        {
            btnEdit.Enabled = false;

            if (!UserSession.IsLoggedIn)
                return;

            try
            {
                DataTable dt =
                    DatabaseHelper.ExecuteQuery(
                        @"
                        SELECT
                            RoutineName,
                            Description,
                            TriggerType,
                            IsEnabled,
                            CreatedAt

                        FROM dbo.Routines

                        WHERE RoutineID = @RoutineID

                        AND UserID = @UserID;
                        ",

                        new SqlParameter(
                            "@RoutineID",
                            routineID
                        ),

                        new SqlParameter(
                            "@UserID",
                            UserSession.UserID
                        )
                    );

                if (dt.Rows.Count == 0)
                {
                    lblRoutineName.Text =
                        "Routine not found";

                    lblDescription.Text = "";

                    lblStatus.Text = "";

                    pnlAction1.Visible = false;

                    pnlAction2.Visible = false;

                    pnlAction3.Visible = false;

                    dtpStartTime.Visible = false;

                    cmbRepeat.Visible = false;

                    lblStartTime.Visible = false;

                    lblRepeat.Visible = false;

                    if (actionsContainer != null)
                    {
                        actionsContainer.Dispose();

                        actionsContainer = null;
                    }

                    return;
                }

                DataRow row = dt.Rows[0];

                lblRoutineName.Text =
                    row["RoutineName"].ToString();

                string description =
                    row["Description"]
                        .ToString() ?? "";

                lblDescription.Text =
                    string.IsNullOrWhiteSpace(
                        description
                    )
                        ? "No description"
                        : description;

                bool isEnabled =
                    Convert.ToBoolean(
                        row["IsEnabled"]
                    );

                lblStatus.Text =
                    isEnabled
                        ? "● ON"
                        : "● OFF";

                lblStatus.ForeColor =
                    isEnabled
                        ? Color.LimeGreen
                        : Color.Red;

                lblSubtitle.Text =
                    "Trigger: " +
                    row["TriggerType"];

                LoadRoutineSchedule();

                LoadRoutineActions();

                btnEdit.Enabled = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Unable to load routine:\n" +
                    ex.Message,

                    "Database Error",

                    MessageBoxButtons.OK,

                    MessageBoxIcon.Error
                );
            }
        }


        // ==========================================
        // LOAD ROUTINE SCHEDULE
        // ==========================================

        private void LoadRoutineSchedule()
        {
            DataTable dt =
                DatabaseHelper.ExecuteQuery(
                    @"
                    SELECT TOP (1)
                        S.ScheduleID,
                        S.StartTime,
                        S.StartDate,
                        S.EndDate

                    FROM dbo.Schedules S

                    INNER JOIN dbo.Routines R
                        ON S.RoutineID = R.RoutineID

                    WHERE S.RoutineID = @RoutineID

                    AND R.UserID = @UserID

                    ORDER BY S.ScheduleID;
                    ",

                    new SqlParameter(
                        "@RoutineID",
                        routineID
                    ),

                    new SqlParameter(
                        "@UserID",
                        UserSession.UserID
                    )
                );

            dtpStartTime.Visible = true;

            cmbRepeat.Visible = true;

            lblStartTime.Visible = true;

            lblRepeat.Visible = true;

            dtpStartTime.Enabled = false;

            cmbRepeat.Enabled = false;

            cmbRepeat.Items.Clear();

            dtpStartTime.Format =
                DateTimePickerFormat.Custom;

            if (dt.Rows.Count == 0)
            {
                dtpStartTime.CustomFormat =
                    "'Not scheduled'";

                cmbRepeat.Items.Add(
                    "Not applicable"
                );

                cmbRepeat.SelectedIndex = 0;

                return;
            }

            DataRow row = dt.Rows[0];

            int scheduleID =
                Convert.ToInt32(
                    row["ScheduleID"]
                );

            dtpStartTime.CustomFormat =
                "hh:mm tt";

            if (row["StartTime"] != DBNull.Value)
            {
                TimeSpan startTime =
                    (TimeSpan)row["StartTime"];

                dtpStartTime.Value =
                    DateTime.Today.Add(startTime);
            }

            DataTable days =
                DatabaseHelper.ExecuteQuery(
                    @"
                    SELECT DISTINCT DayOfWeek

                    FROM dbo.ScheduleDays

                    WHERE ScheduleID = @ScheduleID

                    ORDER BY DayOfWeek;
                    ",

                    new SqlParameter(
                        "@ScheduleID",
                        scheduleID
                    )
                );

            int[] selectedDays =
                days.AsEnumerable()
                    .Select(r =>
                        Convert.ToInt32(
                            r["DayOfWeek"]
                        ))
                    .ToArray();

            string repeat;

            if (row["StartDate"] != DBNull.Value &&
                row["EndDate"] != DBNull.Value &&
                Convert.ToDateTime(
                    row["StartDate"]
                ).Date ==
                Convert.ToDateTime(
                    row["EndDate"]
                ).Date)
            {
                repeat = "Once";
            }
            else if (selectedDays.SequenceEqual(
                new[] { 0, 1, 2, 3, 4, 5, 6 }))
            {
                repeat = "Daily";
            }
            else if (selectedDays.SequenceEqual(
                new[] { 1, 2, 3, 4, 5 }))
            {
                repeat = "Weekdays";
            }
            else if (selectedDays.SequenceEqual(
                new[] { 0, 6 }))
            {
                repeat = "Weekends";
            }
            else if (selectedDays.Length == 0)
            {
                repeat = "Not specified";
            }
            else
            {
                repeat =
                    selectedDays.Length +
                    " days / week";
            }

            cmbRepeat.Items.Add(repeat);

            cmbRepeat.SelectedIndex = 0;
        }


        // ==========================================
        // LOAD ROUTINE ACTIONS
        // ==========================================

        private void LoadRoutineActions()
        {
            DataTable dt =
                DatabaseHelper.ExecuteQuery(
                    @"
                    SELECT
                        A.ActionType,
                        A.ActionValue

                    FROM dbo.RoutineActions A

                    INNER JOIN dbo.Routines R
                        ON A.RoutineID = R.RoutineID

                    WHERE A.RoutineID = @RoutineID

                    AND R.UserID = @UserID

                    ORDER BY
                        A.ActionOrder,
                        A.ActionID;
                    ",

                    new SqlParameter(
                        "@RoutineID",
                        routineID
                    ),

                    new SqlParameter(
                        "@UserID",
                        UserSession.UserID
                    )
                );

            Control parent =
                pnlAction1.Parent ?? throw new InvalidOperationException("Missing routine actions panel.");

            Point actionLocation =
                pnlAction1.Location;

            int actionWidth =
                pnlAction1.Width;

            int actionHeight =
                pnlAction1.Height;

            int actionSpacing =
                Math.Max(
                    5,
                    pnlAction2.Top -
                    pnlAction1.Bottom
                );

            int containerHeight =
                Math.Max(
                    actionHeight,
                    pnlAction3.Bottom -
                    pnlAction1.Top
                );

            pnlAction1.Visible = false;

            pnlAction2.Visible = false;

            pnlAction3.Visible = false;


            // Remove old dynamic container.
            if (actionsContainer != null)
            {
                parent.Controls.Remove(
                    actionsContainer
                );

                actionsContainer.Dispose();
            }


            // Create new actions container.
            actionsContainer =
                new FlowLayoutPanel
                {
                    Location = actionLocation,

                    Size = new Size(
                        actionWidth,
                        containerHeight
                    ),

                    FlowDirection =
                        FlowDirection.TopDown,

                    WrapContents = false,

                    AutoScroll = true,

                    BackColor =
                        parent.BackColor,

                    Padding = new Padding(0),

                    Margin = new Padding(0)
                };

            parent.Controls.Add(
                actionsContainer
            );

            actionsContainer.BringToFront();


            // Display database actions.
            foreach (DataRow row in dt.Rows)
            {
                string action =
                    row["ActionType"]
                        .ToString() ?? "";

                string value =
                    row["ActionValue"]
                        .ToString() ?? "";

                if (!string.IsNullOrWhiteSpace(
                    value))
                {
                    action += " — " + value;
                }

                Label actionLabel =
                    new Label
                    {
                        Text = "✓ " + action,

                        ForeColor = Color.White,

                        BackColor =
                            pnlAction1.BackColor,

                        Font = new Font(
                            "Segoe UI",
                            10
                        ),

                        Size = new Size(
                            Math.Max(
                                1,
                                actionWidth -
                                (dt.Rows.Count > 3
                                    ? SystemInformation
                                        .VerticalScrollBarWidth
                                    : 0)
                            ),

                            actionHeight
                        ),

                        TextAlign =
                            ContentAlignment.MiddleLeft,

                        Padding =
                            new Padding(
                                10, 0, 5, 0
                            ),

                        Margin =
                            new Padding(
                                0, 0, 0,
                                actionSpacing
                            ),

                        AutoEllipsis = true
                    };

                actionsContainer.Controls.Add(
                    actionLabel
                );
            }

            if (dt.Rows.Count == 0)
            {
                Label lblEmpty =
                    new Label
                    {
                        Text =
                            "No actions configured.",

                        ForeColor =
                            Color.LightGray,

                        AutoSize = true,

                        Font = new Font(
                            "Segoe UI",
                            10
                        )
                    };

                actionsContainer.Controls.Add(
                    lblEmpty
                );
            }
        }


        // ==========================================
        // EDIT ROUTINE
        // ==========================================

        private void BtnEdit_Click(
            object? sender,
            EventArgs e)
        {
            if (!UserSession.IsLoggedIn ||
                routineID <= 0)
            {
                return;
            }

            using CreateRoutineForm form =
                new CreateRoutineForm(
                    routineID
                );

            if (form.ShowDialog(this) ==
                DialogResult.OK)
            {
                hasChanges = true;

                LoadRoutineDetails();

                btnCancel.Text = "Close";
            }
        }


        // ==========================================
        // RETURN UPDATE RESULT
        // ==========================================

        protected override void OnFormClosing(
            FormClosingEventArgs e)
        {
            base.OnFormClosing(e);

            if (!e.Cancel && hasChanges)
            {
                DialogResult = DialogResult.OK;
            }
        }
    }
}
