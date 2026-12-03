using Npgsql;
using NpgsqlTypes;
using YuiImport.Application.Interfaces;
using YuiImport.Domain.Imports;

namespace YuiImport.Infrastructure.Services;

public sealed class PostgresDuplicateBatchSession : IDuplicateBatchStore, IAsyncDisposable
{
    private readonly NpgsqlConnection _connection;
    private readonly NpgsqlTransaction _transaction;

    private PostgresDuplicateBatchSession(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    public static async Task<PostgresDuplicateBatchSession> BeginAsync(string connectionString, CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        var transaction = await connection.BeginTransactionAsync(cancellationToken);
        return new PostgresDuplicateBatchSession(connection, transaction);
    }

    public async Task<Occupancy> ReadOccupiedAsync(
        IReadOnlyCollection<string> nationalIds,
        IReadOnlyCollection<string> customerIds,
        CancellationToken cancellationToken)
    {
        var national = new Dictionary<string, KeyOccupant>(StringComparer.Ordinal);
        var customer = new Dictionary<string, KeyOccupant>(StringComparer.Ordinal);
        if (nationalIds.Count == 0 && customerIds.Count == 0)
            return new Occupancy(national, customer);

        await using var command = new NpgsqlCommand(
            """
            SELECT national_id, customer_id, import_job_id, source_record_number
            FROM customers
            WHERE national_id = ANY(@national_ids) OR customer_id = ANY(@customer_ids)
            """,
            _connection,
            _transaction);
        command.Parameters.Add(new NpgsqlParameter("national_ids", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = nationalIds.ToArray()
        });
        command.Parameters.Add(new NpgsqlParameter("customer_ids", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = customerIds.ToArray()
        });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var occupant = new KeyOccupant(reader.GetGuid(2), reader.GetInt32(3));
            national[reader.GetString(0)] = occupant;
            customer[reader.GetString(1)] = occupant;
        }

        return new Occupancy(national, customer);
    }

    public async Task<IReadOnlyCollection<int>> InsertWinnersAsync(
        Guid importJobId,
        IReadOnlyList<ImportCandidate> winners,
        DateTimeOffset importedAt,
        CancellationToken cancellationToken)
    {
        if (winners.Count == 0)
            return Array.Empty<int>();

        // TODO: Npgsql binary COPY into an unindexed temp table can be measured later.
        // COPY directly into customers fails the whole command on one unique conflict,
        // so this path uses INSERT ... ON CONFLICT DO NOTHING and returns the written record numbers.
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO customers (
                customer_id, first_name, last_name, national_id, email, phone,
                birth_date, created_date, import_job_id, source_record_number, imported_at)
            SELECT customer_id, first_name, last_name, national_id, email, phone,
                   birth_date, created_date, @import_job_id, source_record_number, @imported_at
            FROM unnest(
                @customer_ids, @first_names, @last_names, @national_ids, @emails, @phones,
                @birth_dates, @created_dates, @record_numbers)
                AS t(customer_id, first_name, last_name, national_id, email, phone,
                     birth_date, created_date, source_record_number)
            ON CONFLICT DO NOTHING
            RETURNING source_record_number
            """,
            _connection,
            _transaction);
        command.Parameters.Add(new NpgsqlParameter("import_job_id", importJobId));
        command.Parameters.Add(new NpgsqlParameter("imported_at", importedAt));
        command.Parameters.Add(TextArray("customer_ids", winners.Select(row => row.CustomerId)));
        command.Parameters.Add(TextArray("first_names", winners.Select(row => row.FirstName)));
        command.Parameters.Add(TextArray("last_names", winners.Select(row => row.LastName)));
        command.Parameters.Add(TextArray("national_ids", winners.Select(row => row.NationalId)));
        command.Parameters.Add(TextArray("emails", winners.Select(row => row.Email)));
        command.Parameters.Add(TextArray("phones", winners.Select(row => row.Phone)));
        command.Parameters.Add(new NpgsqlParameter("birth_dates", NpgsqlDbType.Array | NpgsqlDbType.Date)
        {
            Value = winners.Select(row => row.BirthDate).ToArray()
        });
        command.Parameters.Add(new NpgsqlParameter("created_dates", NpgsqlDbType.Array | NpgsqlDbType.TimestampTz)
        {
            Value = winners.Select(row => row.CreatedDate).ToArray()
        });
        command.Parameters.Add(new NpgsqlParameter("record_numbers", NpgsqlDbType.Array | NpgsqlDbType.Integer)
        {
            Value = winners.Select(row => row.RecordNumber).ToArray()
        });

        var inserted = new List<int>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            inserted.Add(reader.GetInt32(0));
        return inserted;
    }

    public Task CommitAsync(CancellationToken cancellationToken) =>
        _transaction.CommitAsync(cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await _transaction.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private static NpgsqlParameter TextArray(string name, IEnumerable<string> values) =>
        new(name, NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = values.ToArray() };
}
