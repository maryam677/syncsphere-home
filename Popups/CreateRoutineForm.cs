
using System;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace WinFormsApp2.Popups
{
    public partial class CreateRoutineForm : Form
    {
        private int? editRoutineID;
        private int RequiredRoutineId => editRoutineID ?? throw new InvalidOperationException("Select a routine to edit.");

        private int? existingActionID;

        private int? existingScheduleID;

        private string originalAction = "";

        private string originalRepeat = "";

        private TimeSpan originalStartTime;

        private TextBox txtDescription;

        private CheckBox chkEnabled;

        private bool loadSucceeded = true;

        private bool isEditMode =>
            editRoutineID.HasValue;


        // ==========================================
        // CREATE MODE
        // ==========================================

        public CreateRoutineForm()
        {
            InitializeComponent();
            lblSubtitle.Top = lblTitle.Bottom + 2;
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this, popup: true);

            InitializeRoutineForm();
        }


        // ==========================================
        // EDIT MODE
        // ==========================================

        public CreateRoutineForm(int routineID)
            : this()
        {
            editRoutineID = routineID;

            Text = "Edit Routine";

            btnSave.Text = "Save Changes";

            LoadExistingRoutine();
        }


        // ==========================================
        // INITIALIZE FORM
        // ==========================================

        [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(txtDescription), nameof(chkEnabled))]
        private void InitializeRoutineForm()
        {
            StartPosition =
                FormStartPosition.CenterParent;

            txtRoutineName.MaxLength = 100;

            btnSave.Click -= btnSave_Click;

            btnSave.Click += btnSave_Click;

            cmbTrigger.SelectedIndexChanged -=
                cmbTrigger_SelectedIndexChanged;

            cmbTrigger.SelectedIndexChanged +=
                cmbTrigger_SelectedIndexChanged;

            btnCancel.DialogResult =
                DialogResult.Cancel;

            CancelButton = btnCancel;

            AcceptButton = btnSave;

            if (cmbTrigger.Items.Count > 0)
                cmbTrigger.SelectedIndex = 0;

            if (cmbRepeat.Items.Count > 0)
                cmbRepeat.SelectedIndex = 0;

            if (cmbAction.Items.Count > 0)
                cmbAction.SelectedIndex = 0;

            AddExtraControls();

            UpdateScheduleControls();
        }


        // ==========================================
        // ADD DESCRIPTION AND ENABLED CONTROLS
        // ==========================================

        [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(txtDescription), nameof(chkEnabled))]
        private void AddExtraControls()
        {
            int top = Math.Max(
                btnSave.Bottom,
                btnCancel.Bottom
            ) + 15;

            Label lblDescription = new Label
            {
                Text = "Description",

                ForeColor = Color.White,

                AutoSize = true,

                Location = new Point(25, top)
            };

            txtDescription = new TextBox
            {
                Location = new Point(25, top + 28),

                Width = ClientSize.Width - 50,

                Height = 60,

                Multiline = true,

                MaxLength = 250,

                BackColor =
                    Color.FromArgb(48, 54, 93),

                ForeColor = Color.White,

                PlaceholderText =
                    "Enter routine description..."
            };

            chkEnabled = new CheckBox
            {
                Text = "Enable Routine",

                Checked = true,

                AutoSize = true,

                ForeColor = Color.White,

                BackColor = Color.Transparent,

                Location = new Point(
                    25,
                    txtDescription.Bottom + 12
                )
            };

            Controls.Add(lblDescription);

            Controls.Add(txtDescription);

            Controls.Add(chkEnabled);

            int buttonTop =
                chkEnabled.Bottom + 15;

            btnSave.Top = buttonTop;

            btnCancel.Top = buttonTop;

            ClientSize = new Size(
                ClientSize.Width,
                Math.Max(
                    btnSave.Bottom,
                    btnCancel.Bottom
                ) + 25
            );
        }


        // ==========================================
        // TRIGGER TYPE
        // ==========================================

        private void cmbTrigger_SelectedIndexChanged(
            object? sender,
            EventArgs e)
        {
            UpdateScheduleControls();
        }


        private void UpdateScheduleControls()
        {
            bool isScheduled =
                cmbTrigger.Text == "Time / Schedule";

            dtpStartTime.Enabled = isScheduled;

            cmbRepeat.Enabled = isScheduled;
        }


        // ==========================================
        // SELECT COMBOBOX VALUE
        // ==========================================

        private void SelectComboValue(
            ComboBox combo,
            string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;

            if (!combo.Items.Contains(value))
            {
                combo.Items.Add(value);
            }

            combo.SelectedItem = value;
        }


        // ==========================================
        // LOAD EXISTING ROUTINE
        // ==========================================

        private void LoadExistingRoutine()
        {
            loadSucceeded = false;

            btnSave.Enabled = false;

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
                            IsEnabled

                        FROM dbo.Routines

                        WHERE RoutineID = @RoutineID
                        AND UserID = @UserID;
                        ",

                        new SqlParameter(
                            "@RoutineID",
                            RequiredRoutineId
                        ),

                        new SqlParameter(
                            "@UserID",
                            UserSession.UserID
                        )
                    );

                if (dt.Rows.Count == 0)
                {
                    MessageBox.Show(
                        "Routine not found."
                    );

                    return;
                }

                DataRow row = dt.Rows[0];

                txtRoutineName.Text =
                    row["RoutineName"].ToString();

                txtDescription.Text =
                    row["Description"].ToString();

                chkEnabled.Checked =
                    Convert.ToBoolean(
                        row["IsEnabled"]
                    );

                SelectComboValue(
                    cmbTrigger,
                    row["TriggerType"].ToString() ?? string.Empty
                );

                LoadExistingAction();

                LoadExistingSchedule();

                UpdateScheduleControls();

                loadSucceeded = true;

                btnSave.Enabled = true;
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
        // LOAD EXISTING ACTION
        // ==========================================

        private void LoadExistingAction()
        {
            DataTable dt =
                DatabaseHelper.ExecuteQuery(
                    @"
                    SELECT TOP (1)
                        A.ActionID,
                        A.ActionType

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
                        RequiredRoutineId
                    ),

                    new SqlParameter(
                        "@UserID",
                        UserSession.UserID
                    )
                );

            if (dt.Rows.Count == 0)
                return;

            existingActionID =
                Convert.ToInt32(
                    dt.Rows[0]["ActionID"]
                );

            originalAction =
                dt.Rows[0]["ActionType"]
                    .ToString() ?? "";

            SelectComboValue(
                cmbAction,
                originalAction
            );
        }


        // ==========================================
        // LOAD EXISTING SCHEDULE
        // ==========================================

        private void LoadExistingSchedule()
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
                        RequiredRoutineId
                    ),

                    new SqlParameter(
                        "@UserID",
                        UserSession.UserID
                    )
                );

            if (dt.Rows.Count == 0)
                return;

            DataRow row = dt.Rows[0];

            existingScheduleID =
                Convert.ToInt32(
                    row["ScheduleID"]
                );

            originalStartTime =
                (TimeSpan)row["StartTime"];

            dtpStartTime.Value =
                DateTime.Today.Add(
                    originalStartTime
                );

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
                        existingScheduleID.Value
                    )
                );

            int[] selectedDays =
                days.AsEnumerable()
                    .Select(r =>
                        Convert.ToInt32(
                            r["DayOfWeek"]
                        ))
                    .ToArray();

            string repeat = "Custom";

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

            originalRepeat = repeat;

            SelectComboValue(
                cmbRepeat,
                repeat
            );
        }


        // ==========================================
        // SAVE ROUTINE
        // ==========================================

        private void btnSave_Click(
            object? sender,
            EventArgs e)
        {
            if (!UserSession.IsLoggedIn)
            {
                MessageBox.Show(
                    "Please login first."
                );

                return;
            }

            if (!loadSucceeded)
                return;

            string routineName =
                txtRoutineName.Text.Trim();

            string description =
                txtDescription.Text.Trim();

            string triggerType =
                cmbTrigger.Text.Trim();

            string actionType =
                cmbAction.Text.Trim();

            string repeat =
                cmbRepeat.Text.Trim();

            bool isEnabled =
                chkEnabled.Checked;

            bool isScheduled =
                triggerType == "Time / Schedule";

            if (string.IsNullOrWhiteSpace(
                routineName))
            {
                MessageBox.Show(
                    "Please enter a routine name."
                );

                txtRoutineName.Focus();

                return;
            }

            if (string.IsNullOrWhiteSpace(
                triggerType))
            {
                MessageBox.Show(
                    "Please select a trigger type."
                );

                return;
            }

            if (string.IsNullOrWhiteSpace(
                actionType))
            {
                MessageBox.Show(
                    "Please select an action."
                );

                return;
            }

            if (isScheduled &&
                string.IsNullOrWhiteSpace(repeat))
            {
                MessageBox.Show(
                    "Please select a repeat option."
                );

                return;
            }

            btnSave.Enabled = false;

            try
            {
                using SqlConnection connection =
                    DatabaseConnection.GetConnection();

                connection.Open();

                using SqlTransaction transaction =
                    connection.BeginTransaction();

                try
                {
                    int routineID =
                        SaveRoutineRecord(
                            connection,
                            transaction,
                            routineName,
                            description,
                            triggerType,
                            isEnabled
                        );

                    SaveRoutineAction(
                        connection,
                        transaction,
                        routineID,
                        actionType
                    );

                    if (isScheduled)
                    {
                        SaveRoutineSchedule(
                            connection,
                            transaction,
                            routineID,
                            repeat
                        );
                    }

                    transaction.Commit();
                }
                catch
                {
                    transaction.Rollback();

                    throw;
                }

                DialogResult = DialogResult.OK;

                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Unable to save routine:\n" +
                    ex.Message,

                    "Database Error",

                    MessageBoxButtons.OK,

                    MessageBoxIcon.Error
                );
            }
            finally
            {
                btnSave.Enabled = loadSucceeded;
            }
        }


        // ==========================================
        // INSERT OR UPDATE ROUTINE
        // ==========================================

        private int SaveRoutineRecord(
            SqlConnection connection,
            SqlTransaction transaction,
            string routineName,
            string description,
            string triggerType,
            bool isEnabled)
        {
            string query;

            if (isEditMode)
            {
                query = @"

                    UPDATE dbo.Routines

                    SET
                        RoutineName = @RoutineName,

                        Description = @Description,

                        TriggerType = @TriggerType,

                        IsEnabled = @IsEnabled

                    OUTPUT INSERTED.RoutineID

                    WHERE RoutineID = @RoutineID

                    AND UserID = @UserID;
                ";
            }
            else
            {
                query = @"

                    INSERT INTO dbo.Routines
                    (
                        UserID,
                        RoutineName,
                        Description,
                        TriggerType,
                        IsEnabled,
                        CreatedAt
                    )

                    OUTPUT INSERTED.RoutineID

                    VALUES
                    (
                        @UserID,
                        @RoutineName,
                        @Description,
                        @TriggerType,
                        @IsEnabled,
                        SYSDATETIME()
                    );
                ";
            }

            using SqlCommand command =
                new SqlCommand(
                    query,
                    connection,
                    transaction
                );

            command.Parameters.Add(
                "@UserID",
                SqlDbType.Int
            ).Value = UserSession.UserID;

            command.Parameters.Add(
                "@RoutineName",
                SqlDbType.NVarChar,
                100
            ).Value = routineName;

            command.Parameters.Add(
                "@Description",
                SqlDbType.NVarChar,
                250
            ).Value =
                string.IsNullOrWhiteSpace(description)
                    ? DBNull.Value
                    : (object)description;

            command.Parameters.Add(
                "@TriggerType",
                SqlDbType.NVarChar,
                50
            ).Value = triggerType;

            command.Parameters.Add(
                "@IsEnabled",
                SqlDbType.Bit
            ).Value = isEnabled;

            if (isEditMode)
            {
                command.Parameters.Add(
                    "@RoutineID",
                    SqlDbType.Int
                ).Value = RequiredRoutineId;
            }

            object result =
                command.ExecuteScalar();

            if (result == null ||
                result == DBNull.Value)
            {
                throw new InvalidOperationException(
                    "Routine not found."
                );
            }

            return Convert.ToInt32(result);
        }


        // ==========================================
        // INSERT OR UPDATE ACTION
        // ==========================================

        private void SaveRoutineAction(
            SqlConnection connection,
            SqlTransaction transaction,
            int routineID,
            string actionType)
        {
            if (existingActionID.HasValue &&
                actionType == originalAction)
            {
                return;
            }

            string query;

            if (existingActionID.HasValue)
            {
                query = @"

                    UPDATE dbo.RoutineActions

                    SET
                        ActionType = @ActionType,

                        ActionValue = NULL,

                        DeviceID = NULL

                    WHERE ActionID = @ActionID

                    AND RoutineID = @RoutineID;
                ";
            }
            else
            {
                query = @"

                    INSERT INTO dbo.RoutineActions
                    (
                        RoutineID,
                        DeviceID,
                        ActionType,
                        ActionValue,
                        ActionOrder
                    )

                    VALUES
                    (
                        @RoutineID,
                        NULL,
                        @ActionType,
                        NULL,
                        1
                    );
                ";
            }

            using SqlCommand command =
                new SqlCommand(
                    query,
                    connection,
                    transaction
                );

            command.Parameters.Add(
                "@RoutineID",
                SqlDbType.Int
            ).Value = routineID;

            command.Parameters.Add(
                "@ActionType",
                SqlDbType.NVarChar,
                100
            ).Value = actionType;

            if (existingActionID.HasValue)
            {
                command.Parameters.Add(
                    "@ActionID",
                    SqlDbType.Int
                ).Value = existingActionID.Value;
            }

            if (command.ExecuteNonQuery() == 0)
            {
                throw new InvalidOperationException(
                    "Unable to save routine action."
                );
            }
        }


        // ==========================================
        // INSERT OR UPDATE SCHEDULE
        // ==========================================

        private void SaveRoutineSchedule(
            SqlConnection connection,
            SqlTransaction transaction,
            int routineID,
            string repeat)
        {
            TimeSpan startTime =
                dtpStartTime.Value.TimeOfDay;

            if (existingScheduleID.HasValue &&
                originalStartTime == startTime &&
                originalRepeat == repeat)
            {
                return;
            }

            DateTime startDate =
                DateTime.Today;

            if (repeat == "Once" &&
                startDate.Add(startTime) <=
                DateTime.Now)
            {
                startDate =
                    startDate.AddDays(1);
            }

            if (repeat == "Custom" &&
                !existingScheduleID.HasValue)
            {
                throw new InvalidOperationException(
                    "Please select a valid repeat option."
                );
            }

            int scheduleID;

            string query;

            if (existingScheduleID.HasValue)
            {
                query = @"

                    UPDATE dbo.Schedules

                    SET
                        StartTime = @StartTime,

                        StartDate =
                            CASE
                                WHEN @KeepDates = 1
                                THEN StartDate
                                ELSE @StartDate
                            END,

                        EndDate =
                            CASE
                                WHEN @KeepDates = 1
                                THEN EndDate
                                ELSE @EndDate
                            END

                    OUTPUT INSERTED.ScheduleID

                    WHERE ScheduleID = @ScheduleID

                    AND RoutineID = @RoutineID

                    AND
                    (
                        EndTime IS NULL

                        OR EndTime > @StartTime
                    );
                ";
            }
            else
            {
                query = @"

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
                        NULL,
                        @StartDate,
                        @EndDate,
                        1,
                        SYSDATETIME()
                    );
                ";
            }

            using (SqlCommand command =
                new SqlCommand(
                    query,
                    connection,
                    transaction
                ))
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
                    "@StartDate",
                    SqlDbType.Date
                ).Value = startDate;

                command.Parameters.Add(
                    "@EndDate",
                    SqlDbType.Date
                ).Value =
                    repeat == "Once"
                        ? (object)startDate
                        : DBNull.Value;

                if (existingScheduleID.HasValue)
                {
                    command.Parameters.Add(
                        "@ScheduleID",
                        SqlDbType.Int
                    ).Value =
                        existingScheduleID.Value;

                    command.Parameters.Add(
                        "@KeepDates",
                        SqlDbType.Bit
                    ).Value = repeat == "Custom";
                }

                object result =
                    command.ExecuteScalar();

                if (result == null ||
                    result == DBNull.Value)
                {
                    throw new InvalidOperationException(
                        "Schedule not found or start time " +
                        "must be before end time."
                    );
                }

                scheduleID =
                    Convert.ToInt32(result);
            }

            // Preserve custom repeat days.
            if (repeat == "Custom")
                return;

            int[] days =
                GetRepeatDays(
                    repeat,
                    startDate
                );

            using (SqlCommand command =
                new SqlCommand(
                    @"DELETE FROM dbo.ScheduleDays
                      WHERE ScheduleID = @ScheduleID",
                    connection,
                    transaction
                ))
            {
                command.Parameters.Add(
                    "@ScheduleID",
                    SqlDbType.Int
                ).Value = scheduleID;

                command.ExecuteNonQuery();
            }

            using (SqlCommand command =
                new SqlCommand(
                    @"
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
                    ",
                    connection,
                    transaction
                ))
            {
                command.Parameters.Add(
                    "@ScheduleID",
                    SqlDbType.Int
                ).Value = scheduleID;

                SqlParameter dayParameter =
                    command.Parameters.Add(
                        "@DayOfWeek",
                        SqlDbType.TinyInt
                    );

                foreach (int day in days)
                {
                    dayParameter.Value =
                        (byte)day;

                    command.ExecuteNonQuery();
                }
            }
        }


        // ==========================================
        // REPEAT DAYS
        // ==========================================

        private int[] GetRepeatDays(
            string repeat,
            DateTime startDate)
        {
            switch (repeat)
            {
                case "Daily":

                    return new[]
                    {
                        0, 1, 2, 3, 4, 5, 6
                    };

                case "Weekdays":

                    return new[]
                    {
                        1, 2, 3, 4, 5
                    };

                case "Weekends":

                    return new[]
                    {
                        0, 6
                    };

                case "Once":

                    return new[]
                    {
                        (int)startDate.DayOfWeek
                    };

                default:

                    throw new InvalidOperationException(
                        "Invalid repeat option."
                    );
            }
        }
    }
}
