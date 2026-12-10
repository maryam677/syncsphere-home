using Microsoft.Data.SqlClient;

namespace WinFormsApp2.classes
{
    public static class DatabaseConnection
    {
        private static readonly string connectionString =
            Environment.GetEnvironmentVariable("SYNCSPHERE_CLIENT_CONNECTION_STRING") ??
            @"Server=(localdb)\MSSQLLocalDB;
              Database=SmartHomeDB;
              Integrated Security=True;
              Encrypt=False;";

        public static SqlConnection GetConnection()
        {
            return new SqlConnection(connectionString);
        }

        public static bool TestConnection()
        {
            using (SqlConnection connection = GetConnection())
            {
                connection.Open();
                return true;
            }
        }
    }
}