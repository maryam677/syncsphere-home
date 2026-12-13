
using System;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;
using WinFormsApp2.Popups;

namespace WinFormsApp2
{
    public partial class auth : UserControl
    {
        private AutomationDonutChart chart;
        private AutomationTimeline timeline;

        private DataTable rulesData = new DataTable();

        private FlowLayoutPanel? rulesContainer;

        private TextBox? rulesSearch;

        public auth()
        {
            InitializeComponent();

            // Hide static routine cards
            pnlMorning.Visible = false;
            pnlAway.Visible = false;
            pnlNight.Visible = false;
            pnlVacation.Visible = false;

            // Dynamic routines
            flpRoutines.Visible = true;
            flpRoutines.AutoScroll = true;
            flpRoutines.WrapContents = false;
            flpRoutines.BackColor = pnlContent.BackColor;
            flpRoutines.BringToFront();

            // Automation Overview Chart
            int overviewInset =
                pnlOverview.ClientSize.Width * 15 / 353;

            int chartSize = Math.Max(1, Math.Min(
                180,
                label4.Left - 2 * overviewInset
            ));

            chart = new AutomationDonutChart
            {
                EnabledCount = 0,
                DisabledCount = 0,

                Size = new Size(chartSize, chartSize),

                Location = new Point(
                    overviewInset,
                    overviewTitle.Bottom + overviewInset
                )
            };

            pnlOverview.Controls.Add(chart);
            chart.BringToFront();

            chart.CountsChanged += (_, _) =>
                UpdateOverviewCounts();

            UpdateOverviewCounts();

            // Schedule Timeline
            int scheduleInset = lblScheduleTitle.Left;
            int timelineTop = lblScheduleTitle.Bottom + 8;

            timeline = new AutomationTimeline
                {
                    Location = new Point(
                        scheduleInset,
                        timelineTop
                    ),

                    Size = new Size(
                        Math.Max(1,
                            pnlSchedule.ClientSize.Width -
                            2 * scheduleInset),

                        Math.Max(1,
                            pnlSchedule.ClientSize.Height -
                            timelineTop - scheduleInset)
                    ),

                    Anchor = AnchorStyles.Top |
                             AnchorStyles.Left |
                             AnchorStyles.Right |
                             AnchorStyles.Bottom
                };

            pnlSchedule.Controls.Add(timeline);
            timeline.BringToFront();

            ApplyRoundedUI();

            InitializeRulesUI();

            InitializeTriggersUI(loadImmediately: false);

            InitializeBackgroundWorkerUI();
        }


        // ==========================================
        // AUTOMATION OVERVIEW
        // ==========================================

        private void UpdateOverviewCounts()
        {
            label4.Text =
                $"{chart.EnabledCount + (long)chart.DisabledCount} Total\n" +
                $"{chart.EnabledCount} Enabled\n" +
                $"{chart.DisabledCount} Disabled\n";

            chart.Invalidate();
        }


        // ==========================================
        // LOAD ROUTINES (ASYNC)
        // ==========================================

        private void LoadRoutines()
        {
            _ = LoadRoutinesAsync();
        }

        private async System.Threading.Tasks.Task LoadRoutinesAsync(
            System.Threading.CancellationToken cancellationToken = default)
        {
            if (!UserSession.IsLoggedIn || IsDisposed || Disposing)
                return;

            try
            {
                int userId = UserSession.UserID;

                using DataTable dt = await DatabaseHelper.ExecuteQueryAsync(
                    @"SELECT RoutineID,
                             RoutineName,
                             Description,
                             TriggerType,
                             IsEnabled
                      FROM dbo.Routines
                      WHERE UserID = @UserID
                      ORDER BY RoutineID",
                    cancellationToken,
                    new SqlParameter("@UserID", userId)
                );

                if (IsDisposed || Disposing || userId != UserSession.UserID)
                    return;

                flpRoutines.SuspendLayout();

                try
                {
                    ClearContainer(flpRoutines);

                    foreach (DataRow row in dt.Rows)
                    {
                        Panel card = CreateRoutineCard(row);

                        flpRoutines.Controls.Add(card);
                    }

                    if (dt.Rows.Count == 0)
                    {
                        Label lblEmpty = new Label
                        {
                            Text =
                                "No routines yet. Create your first routine.",

                            ForeColor = Color.LightGray,

                            Font = new Font("Segoe UI", 12),

                            AutoSize = true,

                            Margin = new Padding(15)
                        };

                        flpRoutines.Controls.Add(lblEmpty);
                    }

                    int enabledCount = dt.AsEnumerable()
                        .Count(row =>
                            Convert.ToBoolean(row["IsEnabled"]));

                    int disabledCount =
                        dt.Rows.Count - enabledCount;

                    chart.EnabledCount = enabledCount;
                    chart.DisabledCount = disabledCount;

                    UpdateOverviewCounts();

                    flpRoutines.BackColor =
                        pnlContent.BackColor;

                    flpRoutines.BringToFront();
                }
                finally
                {
                    flpRoutines.ResumeLayout();

                    timeline?.LoadSchedules();
                }
            }
            catch (OperationCanceledException)
            {
                // Cancelled safely when reloading or navigating away.
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                {
                    ShowDatabaseError(
                        "Unable to load routines: " + ex.Message
                    );
                }
            }
        }


        // ==========================================
        // CREATE ROUTINE CARD
        // ==========================================

        private Panel CreateRoutineCard(DataRow row)
        {
            int routineID =
                Convert.ToInt32(row["RoutineID"]);

            string routineName =
                row["RoutineName"].ToString() ?? "";

            string description =
                row["Description"].ToString() ?? "";

            string triggerType =
                row["TriggerType"].ToString() ?? "";

            bool isEnabled =
                Convert.ToBoolean(row["IsEnabled"]);

            Panel card = new Panel
            {
                Size = new Size(307, 228),

                Margin = new Padding(0, 0, 35, 0),

                BackColor = Color.FromArgb(25, 30, 65),

                BackgroundImage = pnlMorning.BackgroundImage,

                BackgroundImageLayout = ImageLayout.Stretch,

                Tag = routineID
            };

            // Select background image
            string name = routineName.ToLowerInvariant();

            string trigger = triggerType.ToLowerInvariant();

            if (name.Contains("morning"))
            {
                card.BackgroundImage =
                    pnlMorning.BackgroundImage;
            }
            else if (name.Contains("night"))
            {
                card.BackgroundImage =
                    pnlNight.BackgroundImage;
            }
            else if (name.Contains("away"))
            {
                card.BackgroundImage =
                    pnlAway.BackgroundImage;
            }
            else if (name.Contains("vacation"))
            {
                card.BackgroundImage =
                    pnlVacation.BackgroundImage;
            }
            else if (trigger.Contains("temperature"))
            {
                card.BackgroundImage =
                    pnlNight.BackgroundImage;
            }
            else if (trigger.Contains("motion") ||
                     trigger.Contains("door"))
            {
                card.BackgroundImage =
                    pnlAway.BackgroundImage;
            }
            else if (trigger.Contains("location"))
            {
                card.BackgroundImage =
                    pnlVacation.BackgroundImage;
            }

            // Routine name
            Label lblName = new Label
            {
                Text = routineName,

                Font = new Font(
                    "Segoe UI",
                    13,
                    FontStyle.Bold
                ),

                ForeColor = Color.White,

                BackColor = Color.Transparent,

                Location = new Point(15, 120),

                Size = new Size(275, 30),

                AutoEllipsis = true
            };

            // Description
            Label lblDesc = new Label
            {
                Text = description,

                Font = new Font("Segoe UI", 9),

                ForeColor = Color.White,

                BackColor = Color.Transparent,

                Location = new Point(15, 150),

                Size = new Size(275, 25),

                AutoEllipsis = true
            };

            // Trigger
            Label lblTrigger = new Label
            {
                Text = triggerType,

                Font = new Font("Segoe UI", 9),

                ForeColor = Color.White,

                BackColor = Color.FromArgb(65, 45, 140),

                Location = new Point(15, 180),

                Size = new Size(230, 32),

                TextAlign = ContentAlignment.MiddleLeft,

                AutoEllipsis = true
            };

            // ON / OFF
            Button lblStatus = new Button
            {
                Text = isEnabled ? "● On" : "● Off",

                Font = new Font(
                    "Segoe UI",
                    10,
                    FontStyle.Bold
                ),

                ForeColor = isEnabled
                    ? Color.LimeGreen
                    : Color.Red,

                BackColor = Color.FromArgb(25, 30, 65),

                FlatStyle = FlatStyle.Flat,

                Location = new Point(225, 10),

                Size = new Size(70, 30),

                Cursor = Cursors.Hand,

                Tag = routineID
            };

            lblStatus.FlatAppearance.BorderSize = 0;

            lblStatus.Click += (s, e) =>
            {
                ToggleRoutine(routineID, isEnabled);
            };

            // Delete
            Button btnDelete = new Button
            {
                Text = "Delete",

                Size = new Size(75, 30),

                Location = new Point(10, 10),

                BackColor = Color.FromArgb(160, 40, 65),

                ForeColor = Color.White,

                FlatStyle = FlatStyle.Flat,

                Font = new Font(
                    "Segoe UI",
                    9,
                    FontStyle.Bold
                ),

                Cursor = Cursors.Hand
            };

            btnDelete.FlatAppearance.BorderSize = 0;

            btnDelete.Click += (s, e) =>
            {
                DeleteRoutine(routineID);
            };

            // Run in Background Worker Thread
            Button btnRunNow = new Button
            {
                Text = "▶ Run Now",

                Size = new Size(120, 30),

                Location = new Point(95, 10),

                BackColor = Color.FromArgb(46, 155, 100),

                ForeColor = Color.White,

                FlatStyle = FlatStyle.Flat,

                Font = new Font(
                    "Segoe UI",
                    9,
                    FontStyle.Bold
                ),

                Cursor = Cursors.Hand
            };

            btnRunNow.FlatAppearance.BorderSize = 0;

            btnRunNow.Click += (s, e) =>
            {
                RunSingleRoutineInBackground(routineID, routineName);
            };

            // Details
            Button btnDetails = new Button
            {
                Text = "▶",

                Size = new Size(45, 32),

                Location = new Point(245, 180),

                BackColor = Color.FromArgb(112, 72, 220),

                ForeColor = Color.White,

                FlatStyle = FlatStyle.Flat,

                Font = new Font(
                    "Segoe UI",
                    10,
                    FontStyle.Bold
                ),

                Cursor = Cursors.Hand
            };

            btnDetails.FlatAppearance.BorderSize = 0;

            btnDetails.Click += (s, e) =>
            {
                ShowRoutineDetails(routineID);
            };

            card.Controls.Add(lblName);
            card.Controls.Add(lblDesc);
            card.Controls.Add(lblTrigger);
            card.Controls.Add(lblStatus);
            card.Controls.Add(btnDelete);
            card.Controls.Add(btnRunNow);
            card.Controls.Add(btnDetails);

            UiRoundHelper.ApplyRoundedRegion(card, WinFormsApp2.Controls.RoundedUIHelper.CardRadius);

            return card;
        }


        // ==========================================
        // TOGGLE ROUTINE
        // ==========================================

        private void ToggleRoutine(
            int routineID,
            bool currentStatus)
        {
            if (!UserSession.IsLoggedIn)
                return;

            try
            {
                int rows = DatabaseHelper.ExecuteNonQuery(
                    @"UPDATE dbo.Routines
                      SET IsEnabled = @IsEnabled
                      WHERE RoutineID = @RoutineID
                      AND UserID = @UserID",

                    new SqlParameter(
                        "@IsEnabled",
                        !currentStatus
                    ),

                    new SqlParameter(
                        "@RoutineID",
                        routineID
                    ),

                    new SqlParameter(
                        "@UserID",
                        UserSession.UserID
                    )
                );

                if (rows == 0)
                {
                    MessageBox.Show("Routine not found.");
                    return;
                }

                LoadRoutines();
            }
            catch (Exception ex)
            {
                ShowDatabaseError(
                    "Unable to update routine: " + ex.Message
                );
            }
        }


        // ==========================================
        // DELETE ROUTINE
        // ==========================================

        private void DeleteRoutine(int routineID)
        {
            if (!UserSession.IsLoggedIn)
                return;

            DialogResult result = MessageBox.Show(
                "Are you sure you want to delete this routine?",
                "Delete Routine",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2
            );

            if (result != DialogResult.Yes)
                return;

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
                            string query = @"

                                IF NOT EXISTS
                                (
                                    SELECT 1
                                    FROM dbo.Routines
                                    WITH (UPDLOCK, HOLDLOCK)
                                    WHERE RoutineID = @RoutineID
                                    AND UserID = @UserID
                                )
                                BEGIN
                                    THROW 50001,
                                    'Routine not found.', 1;
                                END;

                                DELETE FROM dbo.ScheduleDays
                                WHERE ScheduleID IN
                                (
                                    SELECT ScheduleID
                                    FROM dbo.Schedules
                                    WHERE RoutineID = @RoutineID
                                );

                                DELETE FROM dbo.Schedules
                                WHERE RoutineID = @RoutineID;

                                DELETE FROM dbo.RoutineActions
                                WHERE RoutineID = @RoutineID;

                                DELETE FROM dbo.Routines
                                WHERE RoutineID = @RoutineID
                                AND UserID = @UserID;
                            ";

                            using (SqlCommand command =
                                new SqlCommand(
                                    query,
                                    connection,
                                    transaction))
                            {
                                command.Parameters.Add(
                                    "@RoutineID",
                                    SqlDbType.Int
                                ).Value = routineID;

                                command.Parameters.Add(
                                    "@UserID",
                                    SqlDbType.Int
                                ).Value = UserSession.UserID;

                                command.ExecuteNonQuery();
                            }

                            transaction.Commit();
                        }
                        catch
                        {
                            transaction.Rollback();
                            throw;
                        }
                    }
                }

                LoadRoutines();
            }
            catch (Exception ex)
            {
                ShowDatabaseError(
                    "Unable to delete routine: " + ex.Message
                );
            }
        }


        // ==========================================
        // ROUTINE DETAILS
        // ==========================================

        private void ShowRoutineDetails(int routineID)
        {
            if (!UserSession.IsLoggedIn)
                return;

            using (RoutineDetailsForm form =
                new RoutineDetailsForm(routineID))
            {
                if (form.ShowDialog(this) ==
                    DialogResult.OK)
                {
                    LoadRoutines();
                }
            }
        }


        // ==========================================
        // INITIALIZE RULES UI
        // ==========================================

        private void InitializeRulesUI()
        {
            rulesContainer =
                rulesPanel.Controls
                    .Find("ruleRows", true)
                    .FirstOrDefault() as FlowLayoutPanel;

            rulesSearch =
                rulesPanel.Controls
                    .Find("txtSearch", true)
                    .FirstOrDefault() as TextBox;

            if (rulesContainer == null)
            {
                MessageBox.Show(
                    "The ruleRows FlowLayoutPanel was not found."
                );

                return;
            }

            // Hide original static rows
            foreach (Control control in
                rulesContainer.Controls)
            {
                control.Visible = false;
            }

            rulesContainer.AutoScroll = true;

            rulesContainer.FlowDirection =
                FlowDirection.TopDown;

            rulesContainer.WrapContents = false;

            rulesContainer.BackColor =
                rulesPanel.BackColor;

            if (rulesSearch != null)
            {
                rulesSearch.PlaceholderText =
                    "Search rules...";

                rulesSearch.TextChanged +=
                    RulesSearch_TextChanged;
            }

            rulesContainer.SizeChanged += (s, e) =>
            {
                ResizeRuleRows();
            };
        }


        // ==========================================
        // LOAD RULES FROM DATABASE (ASYNC)
        // ==========================================

        private void LoadRules()
        {
            _ = LoadRulesAsync();
        }

        private async System.Threading.Tasks.Task LoadRulesAsync(
            System.Threading.CancellationToken cancellationToken = default)
        {
            if (!UserSession.IsLoggedIn ||
                rulesContainer == null ||
                IsDisposed ||
                Disposing)
                return;

            try
            {
                int userId = UserSession.UserID;

                DataTable newData =
                    await DatabaseHelper.ExecuteQueryAsync(
                        @"SELECT RuleID,
                                 RuleName,
                                 TriggerType,
                                 ConditionValue,
                                 ActionType,
                                 ActionValue,
                                 IsEnabled
                          FROM dbo.AutomationRules
                          WHERE UserID = @UserID
                          ORDER BY RuleID",
                        cancellationToken,
                        new SqlParameter("@UserID", userId)
                    );

                if (IsDisposed || Disposing || userId != UserSession.UserID)
                {
                    newData.Dispose();
                    return;
                }

                rulesData.Dispose();

                rulesData = newData;

                DisplayRules(
                    rulesSearch?.Text.Trim() ?? ""
                );
            }
            catch (OperationCanceledException)
            {
                // Cancelled cleanly during reload or navigation.
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                {
                    ShowDatabaseError(
                        "Unable to load rules: " + ex.Message
                    );
                }
            }
        }


        // ==========================================
        // DISPLAY RULES
        // ==========================================

        private void DisplayRules(string searchText = "")
        {
            if (rulesContainer == null)
                return;

            rulesContainer.SuspendLayout();

            try
            {
                // Remove previous dynamic rows only
                Control[] dynamicRows =
                    rulesContainer.Controls
                        .Cast<Control>()
                        .Where(c =>
                            c.Tag?.ToString() == "DynamicRule")
                        .ToArray();

                foreach (Control control in dynamicRows)
                {
                    rulesContainer.Controls.Remove(control);
                    control.Dispose();
                }

                int displayedCount = 0;

                foreach (DataRow row in rulesData.Rows)
                {
                    string ruleName =
                        row["RuleName"].ToString() ?? "";

                    string trigger =
                        row["TriggerType"].ToString() ?? "";

                    string condition =
                        row["ConditionValue"].ToString() ?? "";

                    string action =
                        row["ActionType"].ToString() ?? "";

                    string combinedText =
                        ruleName + " " +
                        trigger + " " +
                        condition + " " +
                        action;

                    if (!string.IsNullOrWhiteSpace(searchText) &&
                        combinedText.IndexOf(
                            searchText,
                            StringComparison.OrdinalIgnoreCase
                        ) < 0)
                    {
                        continue;
                    }

                    Panel ruleRow = CreateRuleRow(row);

                    rulesContainer.Controls.Add(ruleRow);

                    displayedCount++;
                }

                if (displayedCount == 0)
                {
                    Label lblEmpty = new Label
                    {
                        Text = string.IsNullOrWhiteSpace(searchText)
                            ? "No automation rules yet."
                            : "No matching rules found.",

                        ForeColor = Color.LightGray,

                        Font = new Font("Segoe UI", 10),

                        AutoSize = true,

                        Margin = new Padding(15),

                        Tag = "DynamicRule"
                    };

                    rulesContainer.Controls.Add(lblEmpty);
                }

                ResizeRuleRows();
            }
            finally
            {
                rulesContainer.ResumeLayout();
            }
        }


        // ==========================================
        // CREATE DYNAMIC RULE ROW
        // ==========================================

        private Panel CreateRuleRow(DataRow row)
        {
            int ruleID =
                Convert.ToInt32(row["RuleID"]);

            string ruleName =
                row["RuleName"].ToString() ?? "";

            string triggerType =
                row["TriggerType"].ToString() ?? "";

            string conditionValue =
                row["ConditionValue"].ToString() ?? "";

            string actionType =
                row["ActionType"].ToString() ?? "";

            string actionValue =
                row["ActionValue"].ToString() ?? "";

            bool isEnabled =
                Convert.ToBoolean(row["IsEnabled"]);

            if (!string.IsNullOrWhiteSpace(actionValue))
            {
                actionType += " - " + actionValue;
            }

            Panel ruleRow = new Panel
            {
                Width = Math.Max(
                    100,
                    (rulesContainer?.ClientSize.Width ?? 0) -
                    SystemInformation.VerticalScrollBarWidth -
                    10
                ),

                Height = 90,

                BackColor = Color.FromArgb(32, 39, 78),

                Margin = new Padding(0, 0, 0, 10),

                Tag = "DynamicRule"
            };

            // Rule name
            Label lblName = new Label
            {
                Text = ruleName,

                ForeColor = Color.White,

                Font = new Font(
                    "Segoe UI",
                    11,
                    FontStyle.Bold
                ),

                Location = new Point(12, 7),

                Size = new Size(250, 25),

                AutoEllipsis = true
            };

            // IF condition
            Label lblCondition = new Label
            {
                Text = "IF: " + triggerType +
                       " - " + conditionValue,

                ForeColor = Color.FromArgb(169, 177, 207),

                Font = new Font("Segoe UI", 9),

                Location = new Point(12, 32),

                Size = new Size(300, 23),

                AutoEllipsis = true
            };

            // THEN action
            Label lblAction = new Label
            {
                Text = "THEN: " + actionType,

                ForeColor = Color.FromArgb(180, 155, 255),

                Font = new Font("Segoe UI", 9),

                Location = new Point(12, 56),

                Size = new Size(300, 23),

                AutoEllipsis = true
            };

            // Enable / Disable
            Button btnToggle = new Button
            {
                Text = isEnabled ? "ON" : "OFF",

                Size = new Size(60, 32),

                ForeColor = Color.White,

                BackColor = isEnabled
                    ? Color.FromArgb(112, 72, 220)
                    : Color.FromArgb(80, 85, 110),

                FlatStyle = FlatStyle.Flat,

                Font = new Font(
                    "Segoe UI",
                    9,
                    FontStyle.Bold
                ),

                Cursor = Cursors.Hand
            };

            btnToggle.FlatAppearance.BorderSize = 0;

            btnToggle.Click += (s, e) =>
            {
                ToggleRule(ruleID, isEnabled);
            };

            // Delete Rule
            Button btnDelete = new Button
            {
                Text = "Delete",

                Size = new Size(70, 32),

                ForeColor = Color.White,

                BackColor = Color.FromArgb(160, 40, 65),

                FlatStyle = FlatStyle.Flat,

                Font = new Font(
                    "Segoe UI",
                    9,
                    FontStyle.Bold
                ),

                Cursor = Cursors.Hand
            };

            btnDelete.FlatAppearance.BorderSize = 0;

            btnDelete.Click += (s, e) =>
            {
                DeleteRule(ruleID);
            };

            // Responsive layout
            void ArrangeRow()
            {
                btnDelete.Location = new Point(
                    Math.Max(0, ruleRow.Width - 82),
                    29
                );

                btnToggle.Location = new Point(
                    Math.Max(0, btnDelete.Left - 70),
                    29
                );

                int textWidth =
                    Math.Max(1, btnToggle.Left - 22);

                lblName.Width = textWidth;
                lblCondition.Width = textWidth;
                lblAction.Width = textWidth;
            }

            ruleRow.Controls.Add(lblName);
            ruleRow.Controls.Add(lblCondition);
            ruleRow.Controls.Add(lblAction);
            ruleRow.Controls.Add(btnToggle);
            ruleRow.Controls.Add(btnDelete);

            ArrangeRow();

            ruleRow.SizeChanged += (s, e) =>
            {
                ArrangeRow();
            };

            UiRoundHelper.ApplyRoundedRegion(
                ruleRow,
                WinFormsApp2.Controls.RoundedUIHelper.CardRadius
            );

            UiRoundHelper.ApplyRoundedRegion(
                btnToggle,
                WinFormsApp2.Controls.RoundedUIHelper.ButtonRadius
            );

            UiRoundHelper.ApplyRoundedRegion(
                btnDelete,
                WinFormsApp2.Controls.RoundedUIHelper.ButtonRadius
            );

            return ruleRow;
        }


        // ==========================================
        // RESIZE RULE ROWS
        // ==========================================

        private void ResizeRuleRows()
        {
            if (rulesContainer == null)
                return;

            int width = Math.Max(
                100,
                rulesContainer.ClientSize.Width -
                SystemInformation.VerticalScrollBarWidth -
                10
            );

            foreach (Control control in
                rulesContainer.Controls)
            {
                if (control is Panel &&
                    control.Tag?.ToString() == "DynamicRule")
                {
                    control.Width = width;
                }
            }
        }


        // ==========================================
        // ENABLE / DISABLE RULE
        // ==========================================

        private void ToggleRule(
            int ruleID,
            bool currentStatus)
        {
            if (!UserSession.IsLoggedIn)
                return;

            try
            {
                int rows = DatabaseHelper.ExecuteNonQuery(
                    @"UPDATE dbo.AutomationRules
                      SET IsEnabled = @IsEnabled
                      WHERE RuleID = @RuleID
                      AND UserID = @UserID",

                    new SqlParameter(
                        "@IsEnabled",
                        SqlDbType.Bit
                    )
                    {
                        Value = !currentStatus
                    },

                    new SqlParameter(
                        "@RuleID",
                        SqlDbType.Int
                    )
                    {
                        Value = ruleID
                    },

                    new SqlParameter(
                        "@UserID",
                        SqlDbType.Int
                    )
                    {
                        Value = UserSession.UserID
                    }
                );

                if (rows == 0)
                {
                    MessageBox.Show("Rule not found.");
                    return;
                }

                LoadRules();
            }
            catch (Exception ex)
            {
                ShowDatabaseError(
                    "Unable to update rule: " + ex.Message
                );
            }
        }


        // ==========================================
        // DELETE RULE
        // ==========================================

        private void DeleteRule(int ruleID)
        {
            if (!UserSession.IsLoggedIn)
                return;

            DialogResult result = MessageBox.Show(
                "Are you sure you want to delete this rule?",
                "Delete Rule",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2
            );

            if (result != DialogResult.Yes)
                return;

            try
            {
                int rows = DatabaseHelper.ExecuteNonQuery(
                    @"DELETE FROM dbo.AutomationRules
                      WHERE RuleID = @RuleID
                      AND UserID = @UserID",

                    new SqlParameter(
                        "@RuleID",
                        SqlDbType.Int
                    )
                    {
                        Value = ruleID
                    },

                    new SqlParameter(
                        "@UserID",
                        SqlDbType.Int
                    )
                    {
                        Value = UserSession.UserID
                    }
                );

                if (rows == 0)
                {
                    MessageBox.Show("Rule not found.");
                    return;
                }

                LoadRules();
            }
            catch (Exception ex)
            {
                ShowDatabaseError(
                    "Unable to delete rule: " + ex.Message
                );
            }
        }


        // ==========================================
        // SEARCH RULES
        // ==========================================

        private void RulesSearch_TextChanged(
            object? sender,
            EventArgs e)
        {
            DisplayRules(
                rulesSearch?.Text.Trim() ?? ""
            );
        }


        // ==========================================
        // CREATE ROUTINE
        // ==========================================

        private void btnCreateRoutine_Click_1(
            object sender,
            EventArgs e)
        {
            using (CreateRoutineForm form =
                new CreateRoutineForm())
            {
                form.ShowDialog(this);
            }

            LoadRoutines();
        }


        // ==========================================
        // CREATE RULE
        // ==========================================

        private void btnCreateRule_Click(
            object sender,
            EventArgs e)
        {
            using (CreateRuleForm form =
                new CreateRuleForm())
            {
                if (form.ShowDialog(this) ==
                    DialogResult.OK)
                {
                    LoadRules();
                }
            }
        }


        // ==========================================
        // SCHEDULE
        // ==========================================

        private void btnSchedule_Click(
     object sender,
     EventArgs e)
        {
            using (ScheduleForm form = new ScheduleForm())
            {
                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    timeline?.LoadSchedules();
                }
            }
        }


        // ==========================================
        // ROUNDED UI
        // ==========================================

        private void ApplyRoundedUI()
        {
            UiRoundHelper.ApplyRoundedRegion(
                pnlSchedule, WinFormsApp2.Controls.RoundedUIHelper.CardRadius);

            UiRoundHelper.ApplyRoundedRegion(
                pnlOverview, WinFormsApp2.Controls.RoundedUIHelper.CardRadius);

            UiRoundHelper.ApplyRoundedRegion(
                pnlMorning, WinFormsApp2.Controls.RoundedUIHelper.CardRadius);

            UiRoundHelper.ApplyRoundedRegion(
                pnlAway, WinFormsApp2.Controls.RoundedUIHelper.CardRadius);

            UiRoundHelper.ApplyRoundedRegion(
                pnlNight, WinFormsApp2.Controls.RoundedUIHelper.CardRadius);

            UiRoundHelper.ApplyRoundedRegion(
                pnlVacation, WinFormsApp2.Controls.RoundedUIHelper.CardRadius);

            UiRoundHelper.ApplyRoundedRegion(
                rulesPanel, WinFormsApp2.Controls.RoundedUIHelper.CardRadius);

            UiRoundHelper.ApplyRoundedRegion(
                pnlTriggers, WinFormsApp2.Controls.RoundedUIHelper.CardRadius);

            UiRoundHelper.ApplyRoundedRegion(
                panel2, WinFormsApp2.Controls.RoundedUIHelper.CardRadius);

            UiRoundHelper.ApplyRoundedRegion(
                panel3, WinFormsApp2.Controls.RoundedUIHelper.CardRadius);

            UiRoundHelper.ApplyRoundedRegion(
                panel4, WinFormsApp2.Controls.RoundedUIHelper.CardRadius);

            UiRoundHelper.ApplyRoundedRegion(
                panel5, WinFormsApp2.Controls.RoundedUIHelper.CardRadius);

            UiRoundHelper.ApplyRoundedRegion(
                panel11, WinFormsApp2.Controls.RoundedUIHelper.CardRadius);

            UiRoundHelper.ApplyRoundedRegion(
                panel6, WinFormsApp2.Controls.RoundedUIHelper.CardRadius);

            UiRoundHelper.ApplyRoundedRegion(
                panel8, WinFormsApp2.Controls.RoundedUIHelper.CardRadius);



            UiRoundHelper.ApplyRoundedRegion(
                btnCreateRoutine, WinFormsApp2.Controls.RoundedUIHelper.ButtonRadius);

            UiRoundHelper.ApplyRoundedRegion(
                btnSchedule, WinFormsApp2.Controls.RoundedUIHelper.ButtonRadius);
        }


        // ==========================================
        // CLEAR DYNAMIC CONTAINER
        // ==========================================

        private void ClearContainer(Control container)
        {
            while (container.Controls.Count > 0)
            {
                Control control = container.Controls[0];

                container.Controls.Remove(control);

                control.Dispose();
            }
        }


        // ==========================================
        // DATABASE ERROR
        // ==========================================

        private void ShowDatabaseError(string message)
        {
            MessageBox.Show(
                message,
                "Database Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
        }


        // ==========================================
        // OLD DESIGNER EVENTS
        // ==========================================

        private void btnplay1_Click_3(
            object sender,
            EventArgs e)
        {
            using (RoutineDetailsForm form =
                new RoutineDetailsForm())
            {
                form.ShowDialog(this);
            }
        }

        private void btnAwayPlay_Click(
            object sender,
            EventArgs e)
        {
            using (RoutineDetailsForm form =
                new RoutineDetailsForm())
            {
                form.ShowDialog(this);
            }
        }

        private void btnNightPlay_Click(
            object sender,
            EventArgs e)
        {
            using (RoutineDetailsForm form =
                new RoutineDetailsForm())
            {
                form.ShowDialog(this);
            }
        }

        private void btnVacationPlay_Click(
            object sender,
            EventArgs e)
        {
            using (RoutineDetailsForm form =
                new RoutineDetailsForm())
            {
                form.ShowDialog(this);
            }
        }


        // ==========================================
        // OLD RULE TOGGLE EVENT
        // ==========================================

        private void btnMorningToggle_Click(
            object sender,
            EventArgs e)
        {
            Button btn = (Button)sender;

            if (btn.Text == "ON")
            {
                btn.Text = "OFF";

                btn.BackColor =
                    Color.FromArgb(80, 85, 110);
            }
            else
            {
                btn.Text = "ON";

                btn.BackColor =
                    Color.FromArgb(112, 72, 220);
            }
        }


        // ==========================================
        // OLD DELETE RULE EVENT
        // ==========================================

        private void btnDeleteRule_Click(
            object sender,
            EventArgs e)
        {
            MessageBox.Show(
                "Are you sure you want to delete this rule?",
                "Delete Rule",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning
            );
        }


        // ==========================================
        // TRIGGER DETAILS
        // ==========================================


        private void OpenTrigger_Click(
            object sender,
            EventArgs e)
        {
            if (!UserSession.IsLoggedIn)
                return;

            if (sender is not Control clicked)
                return;

            string triggerType =
                clicked.Tag?.ToString() ?? clicked.Text;

            using (TriggerDetailsForm form =
                new TriggerDetailsForm())
            {
                form.SetTriggerType(triggerType);

                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    LoadTriggers();
                }
            }
        }

    }
}
