using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace PEMS.Tests.TestSupport;

/// <summary>A connection that answers without a server: a query returns one row of empty columns, a row access question is true unless its condition lets nobody through. It keeps what it was asked.</summary>
public sealed class OneRowConnection : DbConnection
{
    private ConnectionState _state = ConnectionState.Closed;
    public List<string> Asked { get; } = [];
    [AllowNull] public override string ConnectionString { get; set; } = "";
    public override string Database => "";
    public override string DataSource => "";
    public override string ServerVersion => "16.0";
    public override ConnectionState State => _state;
    public override void ChangeDatabase(string databaseName) { }
    public override void Open() => _state = ConnectionState.Open;
    public override void Close() => _state = ConnectionState.Closed;
    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();
    protected override DbCommand CreateDbCommand() => new Command(Asked) { Connection = this };

    private sealed class Command(List<string> asked) : DbCommand
    {
        private readonly Microsoft.Data.SqlClient.SqlCommand _parameters = new();   // only its parameter list is used
        [AllowNull] public override string CommandText { get; set; } = "";
        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; } = CommandType.Text;
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }
        protected override DbConnection? DbConnection { get; set; }
        protected override DbParameterCollection DbParameterCollection => _parameters.Parameters;
        protected override DbTransaction? DbTransaction { get; set; }
        public override void Cancel() { }
        public override void Prepare() { }
        public override int ExecuteNonQuery() => throw new NotSupportedException(CommandText);
        public override object? ExecuteScalar()
        {
            asked.Add(CommandText);
            return CommandText.Contains("1 = 0", StringComparison.Ordinal) ? 0 : 1;
        }
        protected override DbParameter CreateDbParameter() => new Microsoft.Data.SqlClient.SqlParameter();
        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            asked.Add(CommandText);
            var table = new DataTable();
            foreach (var _ in CommandText[..CommandText.IndexOf(" FROM ", StringComparison.Ordinal)].Split(", ")) table.Columns.Add();
            table.Rows.Add(table.NewRow());
            return table.CreateDataReader();
        }
    }
}
