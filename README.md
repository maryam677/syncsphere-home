# SyncSphere Smart Home

**Project Name:** SyncSphere Smart Home (CS312 – Modern Development Tools Final Integrated Project, Team 15)

**Project Description:** SyncSphere is a CS312 Windows Forms desktop solution for managing a simulated smart home. The desktop client integrates user authentication, rooms, devices, lighting, energy analytics and reporting, background automation, security monitoring, and notifications backed by SQL Server LocalDB via ADO.NET. A companion Windows Forms TCP server demonstrates concurrent multi-client connections, socket-level authentication, server broadcasts, and real-time synchronization across connected client instances.

## A. Problem Definition & Requirements

### Problem Definition
Modern households often manage smart lights, climate devices, entertainment appliances, energy monitors, and security sensors through disconnected tools that lack unified control, real-time synchronization across multiple sessions, automated scheduling, and clear visibility into energy usage and safety alerts. Without a centralized, database-backed desktop platform and a concurrent network server, device state changes, alerts, and energy metrics cannot stay consistent across users and views, and long-running background operations (such as report generation, telemetry simulation, and schedule execution) risk freezing the user interface.

### Project Objectives
- Provide a unified, responsive Windows Forms GUI for managing rooms, smart devices, lighting, energy consumption, automation routines, security zones, and notifications.
- Persist all accounts, devices, rooms, schedules, energy readings, security events, and notifications in SQL Server LocalDB using parameterized ADO.NET (`Microsoft.Data.SqlClient`) queries and ACID transactions.
- Ensure responsive UI execution through explicit multithreading (`Thread`, `AutoResetEvent`, `lock`) and asynchronous programming (`async`/`await`, `Task.Run`, `IProgress<T>`, `CancellationToken`, `PeriodicTimer`), safely marshaling updates to the UI thread (`InvokeRequired`/`BeginInvoke`).
- Enable real-time multi-client synchronization and server-to-client broadcasting over TCP sockets using newline-delimited UTF-8 JSON frames.
- Visualize device activity, energy trends, battery health, and lighting levels with custom GDI+ graphics, DataGridViews, and data binding.

### Target Users & Main Actors
- **Homeowner / Resident (Primary Client User):** Registers and signs in, organizes rooms and smart devices, toggles quick controls, adjusts lighting brightness/color/presets, monitors energy usage and Eco Mode savings, runs cancellable energy reports, configures automation routines/rules/schedules, arms/disarms simulated security zones, and manages notifications and account preferences.
- **System Administrator / Server Operator:** Starts and stops the standalone TCP server (`SmartHomeServer`), monitors connected client sockets and activity logs, and sends system-wide broadcast announcements to connected clients.
- **Automated Background Workers (System Actors):** Background threads and timers (`AutomationEngine`, `EnergyConsumptionSimulator`, `EnergyReportService`) that evaluate due schedules, record simulated interval readings, and aggregate reports without blocking the UI.

### Main Functional Requirements
1. **Authentication & Account Management:** Register accounts with PBKDF2-SHA256 salted password hashes, sign in with Remember Me support, edit profile details, change password, and configure notification preferences and theme (Dark / Light / System Default).
2. **Rooms & Devices Management:** Create, edit, and delete rooms and devices with dependency-checked transactional cleanup; search and filter devices by room and online status; toggle device power locally or via the TCP server.
3. **Lighting Control & Visualization:** Filter lights by room, control individual lights or whole-room groups, adjust brightness and RGB colors with custom GDI+ controls, apply presets (`Night`, `Relax`), and inspect lighting activity in a data-bound `DataGridView`.
4. **Energy Monitoring, Eco Mode & Reporting:** Track daily/monthly usage, peak hours, room energy tables, top consumers, solar/battery metrics, and GDI+ charts; toggle Eco Mode to reduce simulated power draw and record savings; generate cancellable multi-stage energy reports with progress reporting and CSV export.
5. **Automation & Scheduling:** Create routines, actions, schedules, rules, and temperature triggers; start/stop the background worker thread, queue manual runs, execute all enabled routines in a cancellable batch, and monitor live thread counters and logs.
6. **Security Center & Notifications:** Arm/disarm monitoring, configure security zones, simulate motion/door/lock/camera events, acknowledge or clear alarms, run health diagnostics, view event history in a `DataGridView`, receive real-time alerts and server broadcasts, and mark/delete/clear notifications without deleted-item replay.
7. **TCP Networking & Multi-Client Sync:** Connect to `SmartHomeServer` over TCP (`127.0.0.1:5000`), authenticate socket sessions, send `PING` and text messages, inspect connection status and logs in **Network Connection**, and synchronize device/lighting/security/notification updates across multiple client windows signed into the same account.

## B. Technical Documentation

### Main Project Modules & Features

| Area | Implemented features |
| --- | --- |
| Home dashboard | View device, climate, and security summaries, refresh dashboard data asynchronously, and operate supported devices through Quick Controls. |
| Rooms and devices | Create and manage rooms and devices, filter device lists, and inspect or change device state. |
| Lighting | Filter by room, control individual lights or room groups, adjust brightness and color, apply presets, and inspect lighting activity. |
| Energy | View consumption, cost, peak usage, top devices, and solar or battery information. Generate a cancellable energy report and export it as CSV. Usage includes simulated readings. |
| Automation | Configure routines, rules, schedules, and temperature triggers. Use the worker monitor to start or stop scheduling, run enabled work, cancel a run, and inspect activity. |
| Security and notifications | Arm or disarm security, simulate zone events, view alarm history and system health, and review notifications from the bell or Notifications page. |
| Accounts and networking | Register, sign in, manage account details, and use Network Connection to inspect status, ping the server, or reconnect. The server displays its client list and activity log and can send broadcasts. |

### Project Architecture

| Component | Responsibility |
| --- | --- |
| [WinFormsApp2](WinFormsApp2.csproj) | Client GUI. Each process has its own user session and shares one TCP connection across its pages through `NetworkManager` and `TcpClientService`. The client also uses LocalDB directly for login, data access, and local operations. |
| [SmartHomeServer](SmartHomeServer/SmartHomeServer.csproj) | Server GUI and TCP listener. It manages concurrent connections, authenticates socket sessions, executes supported domain commands against LocalDB, and publishes updates. |
| [SmartHomeDB](Database/SmartHomeDB_Complete.sql) | Shared SQL Server LocalDB database for accounts, rooms, devices, lighting history, automation, energy, security, and notifications. |

### Technologies Used

[SmartHome.sln](SmartHome.sln) builds both applications. Both target `net9.0-windows` and use C#, Windows Forms, GDI+ custom painting (`Graphics`, `LinearGradientBrush`, `GraphicsPath`), ADO.NET (`Microsoft.Data.SqlClient` 6.1.3 with parameterized SQL and `SqlTransaction` Commit/Rollback), `DataGridView` and `DataSource` data binding, and .NET TCP sockets with newline-delimited UTF-8 JSON. The standalone solution under `SecuritySource/` is separate from the main build, which links selected security classes.

### Description of Multithreading & Asynchronous Programming Features

[AutomationEngine](classes/AutomationEngine.cs) starts an explicit background `Thread` for scheduled work and can start an on-demand thread for manual work. It uses an `AutoResetEvent` to wake the scheduler and locks to protect lifecycle and shared state. Cancellation reaches active workers, and the monitor can show that workers are still finishing after a stop request. WinForms updates from background work are marshaled to the UI thread using `InvokeRequired` and `BeginInvoke`, including through [UiThreadHelper](classes/UiThreadHelper.cs).

### Asynchronous programming

The server asynchronously accepts connections and runs a receive loop per client. The client uses asynchronous connect, send, receive, and reply handling. Cancellation tokens support shutdown and cancellation of operations. The dashboard refresh loads data in stages. [EnergyReportService](classes/EnergyReportService.cs) combines asynchronous data access with `Task.Run` for aggregation and CSV generation and reports progress through `IProgress<T>`. [EnergyConsumptionSimulator](classes/EnergyConsumptionSimulator.cs) uses a `PeriodicTimer` to record simulated usage.

### Description of Network Application Features

#### TCP Networking & Protocol

The server listens on IPv4 loopback and supports multiple clients on one port. Messages are UTF-8 JSON framed by newlines. The protocol includes `WELCOME`, `PING`/`PONG`, `MESSAGE`, `BROADCAST`, `AUTH`, and domain requests such as `DEVICE_CONTROL`, `DEVICE_UPDATE`, `LIGHTING_CONTROL`, `SECURITY_EVENT`, and `SECURITY_ALERT`. The client correlates domain replies by request ID. Send locks serialize writes to each connection, and server broadcast writes can run concurrently across connections. Successful domain changes can send updates to other authenticated connections for the same account. The server console broadcast goes to all connected clients.

### Authentication and authorization

The sign-in form verifies the account against `dbo.Users`. New passwords are stored as salted PBKDF2-SHA256 hashes. After local login the client connects to `127.0.0.1:5000` and sends an `AUTH` request. The server independently verifies the password and binds the database user ID to that TCP connection. Both sides restrict TCP authentication to loopback.

Domain requests require an authenticated connection. Server handlers use the bound user ID to scope database operations and check ownership of the affected resources. The registration account type is profile data. Ping, plain messages, and server-console broadcasts are available at the transport level. A failed server login can leave the user signed in to the local application, so verify the **Authenticated** status when demonstrating networking.

### ADO.NET and database transactions

The client and server use parameterized SqlClient commands and Windows integrated authentication. Repositories scope queries through the signed-in user or the owner of the room. Connections, readers, commands and transactions are disposed after each unit of work.

| Operation | Atomic changes |
| --- | --- |
| [Registration](classes/Registration.cs) | A serializable transaction locks the email lookup, rolls back a duplicate and commits the user and default settings together. |
| [Room power and deletion](classes/RoomRepository.cs) | One connection and transaction cover lighting changes, history and other selected online devices. Deletes recheck dependencies inside the transaction before cleanup. A changed preview requires renewed confirmation. |
| [Automation](classes/AutomationEngine.cs) | Execution uses a serializable transaction and explicit rollback on failure. The checks exercise the action executor with an injected SQL error. |
| [Security](classes/SecurityTransitions.cs) | An account lock serializes state changes. The event and eligible notification commit with the state change. Uncommitted work rolls back on disposal. |
| [Simulation](classes/EnergyConsumptionSimulator.cs) | A transaction-owned SQL application lock and device/time existence checks prevent competing clients from recording the same slot. |

### Data binding and graphics

Open **Security** and scroll to event history. The read-only DataGridView binds to a DataTable through its DefaultView. It refreshes from the account snapshot, sorts timestamps as dates, and searches the loaded events across detail, room, severity, source, device and type. Press Esc to clear the filter. The count distinguishes shown rows from total history.

[RoundedPanel](Controls/RoundedPanel.cs) draws anti-aliased GraphicsPath borders. Buffered custom controls display progress, energy trends and lighting activity. The history grid follows the application theme.

## Prerequisites

- Windows with the .NET 9 SDK. For an IDE build, use Visual Studio 2022 17.14 with the **.NET desktop development** workload.
- SQL Server Express LocalDB with the default `MSSQLLocalDB` instance. The database script sets compatibility level 150, so use SQL Server 2019 LocalDB or later.
- SQL Server Management Studio (SSMS) or the `sqlcmd` command-line utility.
- Access to NuGet for package restore and an available TCP port 5000.

### Database Setup Instructions

Run database setup, the server, and both clients under the same Windows account. Both executables use Windows integrated authentication with `(localdb)\MSSQLLocalDB` and expect the database name `SmartHomeDB`.

From PowerShell, clone the repository and install with the SQL Server command-line tools on PATH.

```powershell
git clone https://github.com/maryam677/syncsphere-home.git
Set-Location syncsphere-home
powershell -NoProfile -ExecutionPolicy Bypass -File .\Database\Install.ps1
sqlcmd -S '(localdb)\MSSQLLocalDB' -E -b -d SmartHomeDB -i .\Database\30_VerifyDatabase.sql
```

[Install.ps1](Database/Install.ps1) starts or creates the default instance. For a missing database it runs the UTF-16 [complete script](Database/SmartHomeDB_Complete.sql) with sqlcmd stop-on-error. A fresh installation includes 25 tables and sample records. For an existing database the installer checks core tables and skips installation. It never resets or upgrades an existing database. The verification script targets SmartHomeDB.

### SQL scripts and database configuration

Use the complete script only through the installer on a fresh database. The numbered files contain development steps and sample inserts. Running the entire sequence on an existing installation may change data. For an older compatible database, back it up first, select it explicitly with sqlcmd -d or in SSMS and review [33 notification deletion](Database/33_NotificationDeletion.sql), [34 historical savings](Database/34_EcoModeSavings.sql) and [35 lookup indexes](Database/35_AccessIndexes.sql). Each can be rerun. Earlier schemas may need additional changes.

Both executables accept process environment overrides. For a separate demonstration database, run these commands before starting either executable from the same shell.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Database\Install.ps1 -Database SyncDemo
$env:SYNCSPHERE_CLIENT_CONNECTION_STRING = 'Server=(localdb)\MSSQLLocalDB;Database=SyncDemo;Integrated Security=True;Encrypt=False;'
$env:SYNCSPHERE_SERVER_CONNECTION_STRING = $env:SYNCSPHERE_CLIENT_CONNECTION_STRING
```

Choose **Create Account**, enter a new email, choose and confirm a password of at least eight characters and accept the terms. Create a room and online devices for this account. Sample data belongs to another account.

### Build & Run Instructions

From PowerShell at the repository root, restore and build both applications (or open [SmartHome.sln](SmartHome.sln) in Visual Studio 2022 and build the solution).

```powershell
dotnet restore SmartHome.sln
dotnet build SmartHome.sln --no-restore
```

### Required IP Address & Port Configuration

- **Server Listen Interface:** `IPAddress.Loopback` on TCP port `5000` (configurable in the `SmartHomeServer` GUI).
- **Client Default Target:** `127.0.0.1` (IPv4 loopback), port `5000` (auto-connected during login and configurable in **Network Connection**).
- **Loopback Authentication Policy:** Both client and server enforce loopback (`127.0.0.1`) for `AUTH` credential exchange.

### Server Startup Instructions

1. Run the server project.

   ```powershell
   dotnet run --project .\SmartHomeServer\SmartHomeServer.csproj --no-build
   ```

2. In the server window, enter port **5000** and click **Start Server**. Confirm **Server Online** and leave the window running.
3. Use **Stop Server** or close the server window when finished.

### Client Connection Instructions (Two Authenticated GUI Clients on Localhost)

1. Open two additional PowerShell terminals in the repository root. Run the following once in each terminal.

   ```powershell
   dotnet run --project .\WinFormsApp2.csproj --no-build
   ```

2. Sign in to both windows using the **same registered demo account**. Each process opens a separate TCP connection. Use the same account to observe account-scoped live updates.
3. Confirm **Authenticated** in each client's **Network Connection** window. The server client list should show two sockets, and its log should show two successful authentication entries for the same account.
4. If a client is disconnected, open **Network Connection**, enter `127.0.0.1` and `5000`, and click **Connect**. Enter the account password when prompted. If the socket is already connected and awaiting authentication, use **Sign in** in that window. Use **Ping** to check connectivity.

## Team responsibilities

The [project presentation](SyncSphere_SmartHome_Presentation.pptx) identifies six tracks by person number. The numbers below follow that record.

| Team member | Responsibility |
| --- | --- |
| Person 1 | Standalone TCP server GUI, multi-client handling, broadcasting, and shutdown. |
| Person 2 | Shared TCP client, message framing, connection management, ping, and Network Connection UI. |
| Person 3 | Device inventory and controls, lighting dashboard and presets, and lighting persistence. |
| Person 4 | Energy dashboards, consumption simulation, asynchronous reports, and CSV export. |
| Person 5 | Automation workers and cancellation, asynchronous Home dashboard, and Quick Controls integration. |
| Person 6 | Security networking and notifications, UI-thread marshaling, and live device updates in rooms. |

## Testing results and known limitations

On Windows with SDK 9.0.320 and SQL Server 2019 LocalDB, a clean solution build completed with 0 errors and 17 CS8981 lowercase type-name warnings. The integration runner passed 185 checks against an isolated installation. Run it in an interactive Windows session with port 49315 free and default Eco factors.

```powershell
$db = 'SyncAudit_' + [guid]::NewGuid().ToString('N')
powershell -NoProfile -ExecutionPolicy Bypass -File .\Database\Install.ps1 -Database $db
dotnet run --project Checks -- $db
```

[Checks](Checks/Program.cs) uses an isolated database name beginning with SyncAudit_, creates a unique test account, exercises deletion only on its own test records, and leaves the database for inspection. CSV output stays in the ignored build directory.

| Area | Observed coverage |
| --- | --- |
| SQL | Registration and duplicate rejection, room and device CRUD, scoped reads, session reload after clearing pools, room power commit and forced rollback of a lighting automation action |
| TCP | Server Start and Stop, two authenticated clients in process and a separate authenticated client process, peer power update, restart and reconnect, fragmented and combined messages, malformed JSON recovery |
| Energy | Two simulator instances and repeated sampling, brightness, selective Eco savings, multi-month historical fixtures, period boundaries, quoted CSV, cancellation before work and after progress |
| WinForms | Programmatic STA events and offscreen renders at 96 DPI. Verified registration navigation, sign-in with an isolated preference path, authenticated dashboard, Network Connection Ping, session cleanup and previous-page disposal. Checked selected control bounds at 1024x720, 1280x720 and 1366x768, navigation, modal cancellation, light surfaces, Home cancellation, report generation, bell, Mark All as Read, security grid binding and filtering, logout disposal |
| Automation | Live scheduler tick and shutdown, simulated weekly recurrence, wrong day and disabled cases, concurrent execution, duplicate guard after recreating the engine, batch cancellation and cleanup |
| Security and account | Motion notification and deduplication, acknowledge and clear, door, lock and camera changes, reset and deletion, password changes and stale credential rejection |

[Extended checks](Checks/ExtendedChecks.cs) exercise the application without driving the desktop mouse or keyboard. Recreating the engine tests persisted state within a process. A cold restart and overnight behavior still need manual verification.

### Additional acceptance scenarios and verification limits

The runner checks the paths listed above. Full mouse and keyboard coverage, physical 125% and 150% scaling, Visual Studio design view and extended stress runs were not verified. Static checks found 41 Designer partials with corresponding initialization calls and parsed 51 resource XML files. The scenarios below describe expected behavior, not additional passing tests.

| Page and control | Action | Expected result |
| --- | --- | --- |
| Registration and Login | Submit invalid email, then register valid details. Try incorrect and correct passwords | Invalid entries stay on the form with feedback. Only correct credentials open Home |
| Devices and Rooms | Add a room and a light, edit both names, cancel deletion, then confirm deletion of the test light and empty room after the other tests | Lists and counts update. Cancel preserves data. Confirm removes only the selected record |
| Home, Lighting and Energy | Toggle the light, adjust brightness and color, enable Eco, reload and generate a report after a sample | Power and saved settings agree, supported load falls and CSV matches displayed totals |
| Automation schedule and Stop | Schedule a weekly light change near midnight. Restart after it runs, then run a batch and stop it | One log entry for the due occurrence, no replay on restart, no further pending batch actions |
| Security and bell | Trigger a simulated event, open the bell, select View All, mark one item read and switch to Unread | Badge decreases and the read item remains in All |
| Profile and Account Settings | Save a name, change password, switch theme, log out and sign in again | Name and theme persist, old password fails and a second account sees only its own records |
| Server and Network Connection | Start two desktop clients on the same account, broadcast, toggle a light, stop the server, restart and reconnect | Both clients receive the broadcast and update. Disconnect is visible and synchronization resumes after authentication |
| All pages, popups and server | At 100%, 125% and 150% scaling resize, scroll, tab through controls, open dialogs, use Escape or Cancel in each theme | Labels remain readable, focus visible, actions reachable, rounded edges intact and cancelled edits unsaved |
| Visual Studio Designer | Open the main form, server and edited controls in Design view | Components load without serialization or resource errors |
| Reliability | Repeat navigation and report cancellation for 30 minutes. Launch a separate client configured for an unavailable test database | No sustained handle growth or frozen UI. Connection failure gives actionable feedback |

The application simulates hardware. LocalDB is required even when TCP is offline. TCP uses plaintext on localhost. Console broadcasts can reach every local client, so avoid sending private information.

### Troubleshooting

- For instance registry errors, run `sqllocaldb info MSSQLLocalDB` under the Windows account that runs both applications. A restricted sandbox may lack profile access. If the instance is missing, check `sqllocaldb versions` and the LocalDB installation. Preserve existing files and instances.
- For missing tables, inspect the first sqlcmd error and check both connection overrides. A partial installation needs investigation before reuse. Choose a fresh database name for an independent test.
- If the server cannot bind, choose a free local port and use the same port in Network Connection. Automatic login attempts 5000. Reauthenticate after restarting the server.
- For an empty report, power on an online device, stay signed in for at least 30 seconds and include today in the date range.

## Instructor demonstration

1. Start the server on port 5000 and authenticate two client windows with the same demo account. Show both log entries and ping from a client.
2. Create a room and an online light for that account if needed. Open the relevant Devices or Rooms view on the second client. Toggle the light from the first client and observe the resulting state on both clients. Open Lighting to show brightness, color, or a preset.
3. Enter a short message in the server's broadcast field and click **Broadcast**. Show the resulting system notification in each client's bell or Notifications page.
4. Open Security, configure or choose a usable zone for the demo account, and simulate a zone event or use **Send Alert**. Inspect the resulting event or notification in the other client.
5. On Home, start an asynchronous refresh and show its progress or cancel while it is active. In Automation, create or enable a suitable routine or rule if needed, run enabled work from the monitor, and show the worker status and activity log. Use **Cancel** or **Stop** while work is active.
6. With one client signed in, open Energy and generate a report for a date range with readings. Show progress and export the completed report to CSV.
7. Stop the server and observe the client connection status. Start it again and reconnect through **Network Connection** to demonstrate reauthentication.

### Energy and Eco Mode simulation

Every signed-in client samples online, powered devices approximately every 30 seconds. The simulator estimates kWh as modeled watts multiplied by elapsed seconds divided by 3,600,000. It skips long suspensions. Each local time slot is derived from UTC. Only one batch for a device and slot is recorded even when clients overlap. New databases store eight decimal places. Older four-place databases carry rounding residue in the recording process, so very small loads can initially display zero and closing a client may discard a fractional remainder.

Eco Mode works with either existing Energy Readings schema. Current wattage and savings are calculated live. If the database already has the optional Eco savings column, new readings also track historical savings for reports and CSV exports. Databases without that column continue to record actual consumption and report historical savings as not recorded.

Eco Mode retains 80% of normal active AC power, 85% of brightness-adjusted lighting power, 75% of TV power, and 70% of computer power. These are simulation assumptions. Override the factors with `SYNCSPHERE_ECO_AC_FACTOR`, `SYNCSPHERE_ECO_LIGHTING_FACTOR`, `SYNCSPHERE_ECO_TV_FACTOR`, and `SYNCSPHERE_ECO_COMPUTER_FACTOR`. Use decimal values from 0.50 to 1.00, with the same values on clients sharing a database. Changes take effect after restarting the client. Savings accumulate only on newly recorded readings.

Energy cards and reports identify tariff and CO₂ estimates as unavailable until the account has EnergySettings. The existing database defaults provision a tariff and factor if Eco Mode is the first setting saved. The current model uses a flat tariff and the configured kg CO₂/kWh. For battery runtime at the current modeled load, optionally configure usable capacity with `SYNCSPHERE_BATTERY_USABLE_KWH`; otherwise the page displays the latest stored runtime estimate. The schema does not capture battery capacity, charging state, energy routing, or solar measurement provenance. Solar and weather values are stored observations/forecasts; no live provider or automatic device action is implied. AC devices use baseline active power because the project does not persist a device operating setpoint or compressor duty cycle.

### Simulated Security Center

Security transitions use the existing SQL tables. Configured zones detect simulated motion or door-position changes only from powered, online sensors in that room. Lock and unlock events record a separate simulated lock observation without changing power or door position. Disarming clears the active alarm epoch without changing devices. Acknowledging retains an active alarm; clearing ends it while leaving the system armed. A zone reset clears simulated observations. Automatic simulation runs while a Security Center page is open, is gated by the configured preference and armed status, and uses an account-level SQL lock and cooldown. Cameras have database-backed power and availability; there is no live stream. Device and room deletion retain the established dependency cleanup. Notifications remain independently stored.

Security power estimates use the existing modeled 8 W for powered cameras and alarm equipment and 2 W for powered locks and sensors. The simulator records no active power while a device is OFF or offline. Eco Mode retains normal modeled power for all of these device types.
