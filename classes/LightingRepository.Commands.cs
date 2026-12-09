using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace WinFormsApp2.classes;

internal enum LightingAction { Power, Brightness, Color, Favorite, Settings, Night, Relax, ToggleAll }
internal sealed record LightingChange(LightingAction Action, int? DeviceId = null, int? RoomId = null,
    bool? On = null, int? Brightness = null, string? Color = null, bool? ExpectedPower = null,
    int? ExpectedLevel = null, string? ExpectedColor = null);
internal sealed record LightingResult(int Matched, int Online, int Eligible, int Changed);

internal sealed partial class LightingRepository
{
    internal const string TypeSql = """
        LOWER(LTRIM(RTRIM(REPLACE(REPLACE(D.DeviceType, '-', ' '), '_', ' '))))
        """;
    private const string ColorTypes = "('lighting','smart light','light','smart bulb','bulb','rgb light','color light','smart lighting')";
    internal const string LightTypes = "('lighting','smart light','light','smart bulb','bulb','rgb light','color light','smart lighting','white light','dimmer','white bulb')";
    internal const string SavedLevelSql = "COALESCE(S.Brightness, NULLIF(F.Brightness, 0), 75)";

    internal static bool IsLightingType(string type) =>
        LightTypes.Contains($"'{type.Replace('-', ' ').Replace('_', ' ').Trim().ToLowerInvariant()}'",
            StringComparison.Ordinal) && !type.Contains('\'');
    private const string StoredColor = """
        CASE WHEN UPPER(COALESCE(S.LightColor,F.LightColor)) COLLATE Latin1_General_100_BIN2
            LIKE '#[0-9A-F][0-9A-F][0-9A-F][0-9A-F][0-9A-F][0-9A-F]'
            THEN UPPER(COALESCE(S.LightColor,F.LightColor)) ELSE '#7B48F6' END
        """;
    private const string Owned = $"""
        FROM dbo.Devices D
        JOIN dbo.Rooms R ON R.RoomID=D.RoomID
        LEFT JOIN dbo.DeviceLightingSettings S ON S.DeviceID=D.DeviceID
        LEFT JOIN dbo.LightingSettings F ON F.RoomID=R.RoomID
        WHERE R.UserID=@UserID AND {TypeSql} IN {LightTypes}
        """;

    internal static async Task<LightingResult> ApplyChangeAsync(SqlConnection connection, SqlTransaction transaction,
        int userId, LightingChange change, CancellationToken token, IReadOnlyCollection<int>? deviceIds = null)
    {
        if (userId <= 0 || !Enum.IsDefined(change.Action) || change.DeviceId is <= 0 || change.RoomId is <= 0 ||
            change.Brightness is < 0 or > 100 || change.ExpectedLevel is < 1 or > 100 ||
            (change.Color is { } color && !IsHexColor(color)) ||
            (change.ExpectedColor is { } expectedColor && !IsHexColor(expectedColor)))
            throw new ArgumentException("The lighting selection or value is invalid.");

        string action = change.Action == LightingAction.Power && change.DeviceId is null
            ? change.RoomId.HasValue ? "RoomPower" : "AllPower" : change.Action.ToString();
        using var command = new SqlCommand($"""
            SET NOCOUNT ON;
            SET XACT_ABORT ON;
            DECLARE @Result int;
            EXEC @Result=sys.sp_getapplock @Resource=@Lock, @LockMode='Exclusive',
                @LockOwner='Transaction', @LockTimeout=3000;
            IF @Result<0 THROW 50040, 'Lighting is busy.', 1;
            DECLARE @Current TABLE
            (Id int PRIMARY KEY, RoomId int, IsOn bit, Online bit, Level int, Color char(7), Favorite bit, SupportsColor bit);
            INSERT @Current
            SELECT D.DeviceID, R.RoomID, D.IsOn, D.IsOnline,
                   {SavedLevelSql},
                   {StoredColor},
                   COALESCE(S.IsFavorite,F.IsFavorite,0),
                   CASE WHEN {TypeSql} IN {ColorTypes} THEN 1 ELSE 0 END
            {Owned.Replace("FROM dbo.Devices D", "FROM dbo.Devices D WITH (UPDLOCK, HOLDLOCK)")}
              AND (@DeviceID IS NULL OR D.DeviceID=@DeviceID)
              AND (@RoomID IS NULL OR R.RoomID=@RoomID)
              AND (@Devices IS NULL OR D.DeviceID IN (SELECT Id FROM OPENJSON(@Devices) WITH (Id int '$')));

            DECLARE @Next TABLE (Id int PRIMARY KEY, IsOn bit, Level int, Color char(7), Favorite bit);
            INSERT @Next
            SELECT Id,
                   CASE WHEN @Action IN ('Night','Relax') THEN 1
                        WHEN @Action='ToggleAll' THEN IIF(EXISTS (SELECT 1 FROM @Current WHERE Online=1 AND IsOn=1),0,1)
                        WHEN @Brightness IS NOT NULL THEN IIF(@Brightness=0,0,1)
                        ELSE COALESCE(@On,IsOn) END,
                   COALESCE(NULLIF(@Brightness,0),Level),
                   CASE WHEN SupportsColor=1 THEN COALESCE(@Color,Color) ELSE Color END,
                   CASE WHEN @Action='Favorite' THEN 1-Favorite ELSE Favorite END
            FROM @Current WHERE Online=1 AND (@Action NOT IN ('Color','Settings') OR @Color IS NULL OR SupportsColor=1)
                AND (@ExpectedPower IS NULL OR IsOn=@ExpectedPower)
                AND (@ExpectedLevel IS NULL OR Level=@ExpectedLevel)
                AND (@ExpectedColor IS NULL OR Color=@ExpectedColor);

            DECLARE @Eligible int = (SELECT COUNT(*) FROM @Next);
            DELETE N FROM @Next N JOIN @Current C ON C.Id=N.Id
            WHERE N.IsOn=C.IsOn AND N.Level=C.Level AND N.Color=C.Color AND N.Favorite=C.Favorite;

            UPDATE D SET IsOn=N.IsOn FROM dbo.Devices D JOIN @Next N ON N.Id=D.DeviceID
            WHERE D.IsOn<>N.IsOn;
            UPDATE S SET Brightness=N.Level, LightColor=N.Color, IsFavorite=N.Favorite, UpdatedAt=SYSDATETIME()
                FROM dbo.DeviceLightingSettings S JOIN @Next N ON N.Id=S.DeviceID;
            INSERT dbo.DeviceLightingSettings(DeviceID,Brightness,LightColor,IsFavorite)
            SELECT N.Id,N.Level,N.Color,N.Favorite FROM @Next N WHERE NOT EXISTS
                (SELECT 1 FROM dbo.DeviceLightingSettings S WHERE S.DeviceID=N.Id);

            INSERT dbo.LightingHistory(RoomID,DeviceID,Brightness,ActionType,PreviousValue,NewValue)
            SELECT C.RoomId,C.Id,IIF(N.IsOn=1,N.Level,0),@Action,
                   CASE WHEN @Action='Favorite' THEN IIF(C.Favorite=1,'Favorite','Unstarred')
                        ELSE CONCAT(IIF(C.IsOn=1,'On','Off'),' / ',IIF(C.IsOn=1,C.Level,0),'% / ',C.Color) END,
                   CASE WHEN @Action='Favorite' THEN IIF(N.Favorite=1,'Favorite','Unstarred')
                        ELSE CONCAT(IIF(N.IsOn=1,'On','Off'),' / ',IIF(N.IsOn=1,N.Level,0),'% / ',N.Color) END
            FROM @Next N JOIN @Current C ON C.Id=N.Id;

            -- The device audit and room chart have different levels of aggregation.
            INSERT dbo.LightingHistory(RoomID,Brightness,ActionType)
            SELECT D.RoomID,
                   CAST(ROUND(AVG(CAST(CASE WHEN D.IsOn=1 AND D.IsOnline=1 THEN {SavedLevelSql} ELSE 0 END AS decimal(9,2))),0) AS tinyint),
                   'RoomBrightness'
            FROM dbo.Devices D
            JOIN dbo.Rooms R ON R.RoomID=D.RoomID
            LEFT JOIN dbo.DeviceLightingSettings S ON S.DeviceID=D.DeviceID
            LEFT JOIN dbo.LightingSettings F ON F.RoomID=D.RoomID
            WHERE R.UserID=@UserID AND {TypeSql} IN {LightTypes}
              AND EXISTS (
                  SELECT 1 FROM @Next N JOIN @Current C ON C.Id=N.Id
                  WHERE C.RoomId=R.RoomID AND (N.IsOn<>C.IsOn OR (N.IsOn=1 AND N.Level<>C.Level))
              )
            GROUP BY D.RoomID;

            SELECT (SELECT COUNT(*) FROM @Current),
                   (SELECT COUNT(*) FROM @Current WHERE Online=1), @Eligible,
                   (SELECT COUNT(*) FROM @Next);
            """, connection, transaction);
        command.Parameters.AddRange(new[]
        {
            Parameter("@UserID", SqlDbType.Int, userId),
            Text("@Lock", 100, $"SmartHome.Lighting.{userId}"),
            Parameter("@DeviceID", SqlDbType.Int, change.DeviceId),
            Parameter("@RoomID", SqlDbType.Int, change.RoomId),
            Text("@Devices", -1, deviceIds is null ? null : JsonSerializer.Serialize(deviceIds)),
            Text("@Action", 32, action),
            Parameter("@On", SqlDbType.Bit, change.On),
            Parameter("@Brightness", SqlDbType.Int, change.Brightness),
            Text("@Color", 7, change.Color?.ToUpperInvariant()),
            Parameter("@ExpectedPower", SqlDbType.Bit, change.ExpectedPower),
            Parameter("@ExpectedLevel", SqlDbType.Int, change.ExpectedLevel),
            Text("@ExpectedColor", 7, change.ExpectedColor)
        });
        LightingResult result;
        using (var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            await reader.ReadAsync(token).ConfigureAwait(false);
            result = new(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3));
        }
        return result;
    }

    private static bool IsHexColor(string value) => value.Length == 7 && value[0] == '#' &&
        value.Skip(1).All(Uri.IsHexDigit);

    private static SqlParameter Parameter(string name, SqlDbType type, object? value) =>
        new(name, type) { Value = value ?? DBNull.Value };

    private static SqlParameter Text(string name, int length, string? value) =>
        new(name, SqlDbType.NVarChar, length) { Value = (object?)value ?? DBNull.Value };
}
