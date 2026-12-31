namespace NetLens.Modules.Storage.Sqlite;

using Microsoft.Data.Sqlite;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;

/// <summary>SQLite 连接工厂：本地路径校验（禁止网络路径）、版本断言（≥ 3.53.4）与 WAL 约束。</summary>
public sealed class SqliteConnectionFactory
{
    /// <summary>允许的最低 SQLite 版本（WAL-reset 损坏缺陷修复下限）。</summary>
    public const string MinimumSqliteVersion = "3.53.4";

    private readonly string _connectionString;

    /// <summary>构造连接工厂并确保目录存在。</summary>
    public SqliteConnectionFactory(string databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "storage.sqlite.empty_path", "数据库路径不能为空。"));
        }

        if (IsNetworkPath(databasePath))
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Unsupported,
                "storage.sqlite.network_path",
                "SQLite 会话库不支持网络路径（WAL 要求本地磁盘）。",
                Hint: "请改用本地磁盘路径。"));
        }

        DatabasePath = Path.GetFullPath(databasePath);
        var directory = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        }.ToString();
    }

    /// <summary>数据库文件绝对路径。</summary>
    public string DatabasePath { get; }

    /// <summary>打开连接并应用 PRAGMA 与版本断言；失败时释放连接。</summary>
    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        try
        {
            // 审计 AUD-07：busy_timeout 必须先于 journal_mode 设置——多个进程同时首次打开新库时，
            // 切换 WAL 需要写锁，未设超时会立即 SQLITE_BUSY，导致并发首次打开随机失败。
            Execute(connection, "PRAGMA busy_timeout=5000;");
            Execute(connection, "PRAGMA journal_mode=WAL;");
            Execute(connection, "PRAGMA synchronous=NORMAL;");
            Execute(connection, "PRAGMA foreign_keys=ON;");
            EnsureVersion(connection);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>执行非查询语句。</summary>
    internal static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>比较 <c>a.b.c</c> 形式版本号；仅解析前三段数字。</summary>
    internal static int CompareVersions(string left, string right)
    {
        var leftParts = ParseVersion(left);
        var rightParts = ParseVersion(right);
        for (var i = 0; i < 3; i++)
        {
            var diff = leftParts[i].CompareTo(rightParts[i]);
            if (diff != 0)
            {
                return diff;
            }
        }

        return 0;
    }

    private static int[] ParseVersion(string text)
    {
        var parts = new int[3];
        var tokens = text.Split('.');
        for (var i = 0; i < 3 && i < tokens.Length; i++)
        {
            _ = int.TryParse(tokens[i], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out parts[i]);
        }

        return parts;
    }

    private static void EnsureVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT sqlite_version();";
        var version = command.ExecuteScalar() as string ?? "0.0.0";
        if (CompareVersions(version, MinimumSqliteVersion) < 0)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Unsupported,
                "storage.sqlite.version",
                $"SQLite 版本过低：{version}，要求 ≥ {MinimumSqliteVersion}。",
                Hint: "请更新 SQLitePCLRaw 捆绑包后重试。"));
        }
    }

    private static bool IsNetworkPath(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal);
}
