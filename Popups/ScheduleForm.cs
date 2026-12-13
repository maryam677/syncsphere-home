
using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace WinFormsApp2.Popups
{
    public partial class ScheduleForm : Form
    {
        public ScheduleForm()
        {
            InitializeComponent();
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this, popup: true);

            InitializeScheduleForm();

            LoadRoutines();
        }


        // ==========================================
        // INITIALIZE FORM
        // ==========================================

        private void InitializeScheduleForm()
        {
            StartPosition = FormStartPosition.CenterParent;

            btnSave.BackColor =
                Color.FromArgb(112, 72, 220);

            btnSave.ForeColor = Color.White;

            btnSave.Text = "Save Schedule";

            btnSave.Click += btnSave_Click;

            btnCancel.DialogResult = DialogResult.Cancel;

            CancelButton = btnCancel;

            AcceptButton = btnSave;

            // Start time
            dtpStart.Format = DateTimePickerFormat.Custom;

            dtpStart.CustomFormat = "hh:mm tt";

            dtpStart.ShowUpDown = true;

            dtpStart.Value =
                DateTime.Today.AddHours(8);

            // End time
            dtpEnd.Format = DateTimePickerFormat.Custom;

            dtpEnd.CustomFormat = "hh:mm tt";

            dtpEnd.ShowUpDown = true;

            dtpEnd.Value =
                DateTime.Today.AddHours(9);

            // Default enabled status
            chkEnabled.Checked = true;

            // Default selected days
            chkSun.Checked = false;
            chkMon.Checked = false;
            chkTue.Checked = false;
            chkWed.Checked = false;
            chkThu.Checked = false;
            chkFri.Checked = false;
            chkSat.Checked = false;
        }


        // ==========================================
        // LOAD ROUTINES FROM DATABASE
        // ==========================================

        private void LoadRoutines()
        {
            btnSave.Enabled = false;

            if (!UserSession.IsLoggedIn)
            {
                return;
            }

            try
            {
                DataTable dt =
                    DatabaseHelper.ExecuteQuery(
                        @"SELECT RoutineID,
                                 RoutineName
                          FROM dbo.Routines
                          WHERE UserID = @UserID
                          ORDER BY RoutineName",

                        new SqlParameter(
                            "@UserID",
                            SqlDbType.Int
                        )
                        {
                            Value = UserSession.UserID
                        }
                    );

                cmbRoutine.DataSource = null;

                cmbRoutine.Items.Clear();

                cmbRoutine.DisplayMember = "RoutineName";

                cmbRoutine.ValueMember = "RoutineID";

                cmbRoutine.DataSource = dt;

                cmbRoutine.SelectedIndex = -1;

                btnSave.Enabled = dt.Rows.Count > 0;

                if (dt.Rows.Count == 0)
                {
                    lblSubtitle.Text =
                        "Create a routine before adding a schedule.";
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Unable to load routines: " + ex.Message,
                    "Database Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
            }
        }


        // ==========================================
        // GET SELECTED DAYS
        // ==========================================

        private List<byte> GetSelectedDays()
        {
            List<byte> selectedDays =
                new List<byte>();

            if (chkSun.Checked)
                selectedDays.Add(0);

            if (chkMon.Checked)
                selectedDays.Add(1);

            if (chkTue.Checked)
                selectedDays.Add(2);

            if (chkWed.Checked)
                selectedDays.Add(3);

            if (chkThu.Checked)
                selectedDays.Add(4);

            if (chkFri.Checked)
                selectedDays.Add(5);

            if (chkSat.Checked)
                selectedDays.Add(6);

            return selectedDays;
        }


        // ==========================================
        // SAVE SCHEDULE
        // ==========================================

        private void btnSave_Click(
            object? sender,
            EventArgs e)
        {
            if (!UserSession.IsLoggedIn)
            {
                MessageBox.Show(
                    "Please log in first."
                );

                return;
            }

            // Validate routine
            if (cmbRoutine.SelectedIndex == -1 ||
                cmbRoutine.SelectedValue == null)
            {
                MessageBox.Show(
                    "Please select a routine.",
                    "Validation",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning
                );

                cmbRoutine.Focus();

                return;
            }

            int routineID =
                Convert.ToInt32(
                    cmbRoutine.SelectedValue
                );

            // Get selected times
            TimeSpan startTime =
                new TimeSpan(
                    dtpStart.Value.Hour,
                    dtpStart.Value.Minute,
                    0
                );

            TimeSpan endTime =
                new TimeSpan(
                    dtpEnd.Value.Hour,
                    dtpEnd.Value.Minute,
                    0
                );

            // Validate times
            if (endTime <= startTime)
            {
                MessageBox.Show(
                    "End time must be after start time.",
                    "Validation",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning
                );

                dtpEnd.Focus();

                return;
            }

            // Validate selected days
            List<byte> selectedDays =
                GetSelectedDays();

            if (selectedDays.Count == 0)
            {
                MessageBox.Show(
                    "Please select at least one day.",
                    "Validation",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning
                );

                return;
            }

            bool isEnabled = chkEnabled.Checked;

            btnSave.Enabled = false;

            try
            {
                using (SqlConnection connection =
                    DatabaseConnection.GetConnection())
                {
                    connection.Open();

                    using (SqlTransaction transaction =
                        connection.BeginTransaction())
                    {
                        try
                        {
                            // Verify routine ownership
                            string checkQuery = @"

                                SELECT COUNT(*)
                                FROM dbo.Routines
                                WITH (UPDLOCK, HOLDLOCK)
                                WHERE RoutineID = @RoutineID
                                AND UserID = @UserID;
                            ";

                            using (SqlCommand checkCommand =
                                new SqlCommand(
                                    checkQuery,
                                    connection,
                                    transaction))
                            {
                                checkCommand.Parameters.Add(
                                    "@RoutineID",
                                    SqlDbType.Int
                                ).Value = routineID;

                                checkCommand.Parameters.Add(
                                    "@UserID",
                                    SqlDbType.Int
                                ).Value = UserSession.UserID;

                                int count = Convert.ToInt32(
                                    checkCommand.ExecuteScalar()
                                );

                                if (count == 0)
                                {
                                    throw new Exception(
                                        "Routine not found."
                                    );
                                }
                            }


                            // ==================================
                            // INSERT SCHEDULE
                            // ==================================

                            string insertScheduleQuery = @"

                                INSERT INTO dbo.Schedules
                                (
                                    RoutineID,
                                    StartTime,
                                    EndTime,
                                    StartDate,
                                    EndDate,
                                    IsEnabled,
                                    CreatedAt
                                )

                                OUTPUT INSERTED.ScheduleID

                                VALUES
                                (
                                    @RoutineID,
                                    @StartTime,
                                    @EndTime,
                                    @StartDate,
                                    NULL,
                                    @IsEnabled,
                                    SYSDATETIME()
                                );
                            ";

                            int scheduleID;

                            using (SqlCommand command =
                                new SqlCommand(
                                    insertScheduleQuery,
                                    connection,
                                    transaction))
                            {
                                command.Parameters.Add(
                                    "@RoutineID",
                                    SqlDbType.Int
                                ).Value = routineID;

                                command.Parameters.Add(
                                    "@StartTime",
                                    SqlDbType.Time
                                ).Value = startTime;

                                command.Parameters.Add(
                                    "@EndTime",
                                    SqlDbType.Time
                                ).Value = endTime;

                                command.Parameters.Add(
                                    "@StartDate",
                                    SqlDbType.Date
                                ).Value = DateTime.Today;

                                command.Parameters.Add(
                                    "@IsEnabled",
                                    SqlDbType.Bit
                                ).Value = isEnabled;

                                scheduleID =
                                    Convert.ToInt32(
                                        command.ExecuteScalar()
                                    );
                            }


                            // ==================================
                            // INSERT SCHEDULE DAYS
                            // ==================================

                            string insertDaysQuery = @"

                                INSERT INTO dbo.ScheduleDays
                                (
                                    ScheduleID,
                                    DayOfWeek
                                )

                                VALUES
                                (
                                    @ScheduleID,
                                    @DayOfWeek
                                );
                            ";

                            using (SqlCommand dayCommand =
                                new SqlCommand(
                                    insertDaysQuery,
                                    connection,
                                    transaction))
                            {
                                dayCommand.Parameters.Add(
                                    "@ScheduleID",
                                    SqlDbType.Int
                                ).Value = scheduleID;

                                SqlParameter dayParameter =
                                    dayCommand.Parameters.Add(
                                        "@DayOfWeek",
                                        SqlDbType.TinyInt
                                    );

                                foreach (byte day in selectedDays)
                                {
                                    dayParameter.Value = day;

                                    dayCommand.ExecuteNonQuery();
                                }
                            }

                            // Save all changes
                            transaction.Commit();
                        }
                        catch
                        {
                            transaction.Rollback();

                            throw;
                        }
                    }
                }

                DialogResult = DialogResult.OK;

                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Unable to save schedule: " + ex.Message,
                    "Database Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
            }
            finally
            {
                btnSave.Enabled = true;
            }
        }
    }
}
