using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using YuiImport.Application.Interfaces;
using YuiImport.Domain.Entities;
using YuiImport.Domain.Imports;
using YuiImport.Infrastructure.Persistence;

namespace YuiImport.Infrastructure.Repositories;

public sealed class PostgresCustomerBulkWriter : ICustomerBulkWriter, IDuplicateBatchStore
{
    private readonly ImportDbContext _db;

    public PostgresCustomerBulkWriter(ImportDbContext db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<int>> InsertAsync(
        IReadOnlyCollection<Customer> customers,
        CancellationToken cancellationToken)
    {
        if (customers.Count == 0)
            return Array.Empty<int>();

        var connection = (NpgsqlConnection)_db.Database.GetDbConnection();
        var transaction = _db.Database.CurrentTransaction?.GetDbTransaction() as NpgsqlTransaction
            ?? throw new InvalidOperationException("Bulk customer insertion requires an active database transaction.");

        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync(cancellationToken);

        await using (var createCommand = new NpgsqlCommand(
            """
            CREATE TEMP TABLE customer_import_stage (
                customer_id text NOT NULL,
                first_name text NOT NULL,
                last_name text NOT NULL,
                national_id text NOT NULL,
                email text NOT NULL,
                phone text NOT NULL,
                birth_date date NOT NULL,
                created_date timestamp with time zone NOT NULL,
                import_job_id uuid NOT NULL,
                source_record_number integer NOT NULL,
                imported_at timestamp with time zone NOT NULL
            ) ON COMMIT DROP;
            """, connection, transaction))
        {
            await createCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var importer = await connection.BeginBinaryImportAsync(
            """
            COPY customer_import_stage (
                customer_id, first_name, last_name, national_id, email, phone,
                birth_date, created_date, import_job_id, source_record_number, imported_at
            ) FROM STDIN (FORMAT BINARY)
            """, cancellationToken))
        {
            foreach (var customer in customers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await importer.StartRowAsync(cancellationToken);
                await importer.WriteAsync(customer.CustomerId, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(customer.FirstName, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(customer.LastName, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(customer.NationalId, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(customer.Email, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(customer.Phone, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(customer.BirthDate, NpgsqlDbType.Date, cancellationToken);
                await importer.WriteAsync(customer.CreatedDate, NpgsqlDbType.TimestampTz, cancellationToken);
                await importer.WriteAsync(customer.ImportJobId, NpgsqlDbType.Uuid, cancellationToken);
                await importer.WriteAsync(customer.SourceRecordNumber, NpgsqlDbType.Integer, cancellationToken);
                await importer.WriteAsync(customer.ImportedAt, NpgsqlDbType.TimestampTz, cancellationToken);
            }

            await importer.CompleteAsync(cancellationToken);
        }

        var insertedRecords = new HashSet<int>();
        await using (var insertCommand = new NpgsqlCommand(
            """
            INSERT INTO customers (
                customer_id, first_name, last_name, national_id, email, phone,
                birth_date, created_date, import_job_id, source_record_number, imported_at
            )
            SELECT
                customer_id, first_name, last_name, national_id, email, phone,
                birth_date, created_date, import_job_id, source_record_number, imported_at
            FROM customer_import_stage
            ORDER BY source_record_number
            ON CONFLICT DO NOTHING
            RETURNING source_record_number;
            """, connection, transaction))
        {
            await using var reader = await insertCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                insertedRecords.Add(reader.GetInt32(0));
        }

        return customers
            .Where(customer => !insertedRecords.Contains(customer.SourceRecordNumber))
            .Select(customer => customer.SourceRecordNumber)
            .ToArray();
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

        var (connection, transaction) = GetCurrentConnectionAndTransaction();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync(cancellationToken);

        await using var command = new NpgsqlCommand(
            """
            SELECT national_id, customer_id, import_job_id, source_record_number
            FROM customers
            WHERE national_id = ANY(@national_ids)
               OR customer_id = ANY(@customer_ids)
            """,
            connection,
            transaction);

        command.Parameters.Add(new NpgsqlParameter(
            "national_ids",
            NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = nationalIds.ToArray()
        });
        command.Parameters.Add(new NpgsqlParameter(
            "customer_ids",
            NpgsqlDbType.Array | NpgsqlDbType.Text)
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

        var (connection, transaction) = GetCurrentConnectionAndTransaction();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync(cancellationToken);

        await using (var createStage = new NpgsqlCommand(
            """
            CREATE TEMP TABLE IF NOT EXISTS customer_duplicate_stage (
                customer_id text NOT NULL,
                first_name text NOT NULL,
                last_name text NOT NULL,
                national_id text NOT NULL,
                email text NOT NULL,
                phone text NOT NULL,
                birth_date date NOT NULL,
                created_date timestamp with time zone NOT NULL,
                import_job_id uuid NOT NULL,
                source_record_number integer NOT NULL,
                imported_at timestamp with time zone NOT NULL
            ) ON COMMIT DROP;
            """,
            connection,
            transaction))
        {
            await createStage.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var clearStage = new NpgsqlCommand(
            "TRUNCATE TABLE customer_duplicate_stage;",
            connection,
            transaction))
        {
            await clearStage.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var importer = await connection.BeginBinaryImportAsync(
            """
            COPY customer_duplicate_stage (
                customer_id, first_name, last_name, national_id, email, phone,
                birth_date, created_date, import_job_id, source_record_number, imported_at
            ) FROM STDIN (FORMAT BINARY)
            """,
            cancellationToken))
        {
            foreach (var winner in winners)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await importer.StartRowAsync(cancellationToken);
                await importer.WriteAsync(winner.CustomerId, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(winner.FirstName, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(winner.LastName, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(winner.NationalId, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(winner.Email, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(winner.Phone, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(winner.BirthDate, NpgsqlDbType.Date, cancellationToken);
                await importer.WriteAsync(winner.CreatedDate.ToUniversalTime(), NpgsqlDbType.TimestampTz, cancellationToken);
                await importer.WriteAsync(importJobId, NpgsqlDbType.Uuid, cancellationToken);
                await importer.WriteAsync(winner.RecordNumber, NpgsqlDbType.Integer, cancellationToken);
                await importer.WriteAsync(importedAt.ToUniversalTime(), NpgsqlDbType.TimestampTz, cancellationToken);
            }

            await importer.CompleteAsync(cancellationToken);
        }

        var insertedRecords = new HashSet<int>();
        await using (var insertCommand = new NpgsqlCommand(
            """
            INSERT INTO customers (
                customer_id, first_name, last_name, national_id, email, phone,
                birth_date, created_date, import_job_id, source_record_number, imported_at
            )
            SELECT
                customer_id, first_name, last_name, national_id, email, phone,
                birth_date, created_date, import_job_id, source_record_number, imported_at
            FROM customer_duplicate_stage
            ORDER BY source_record_number
            ON CONFLICT DO NOTHING
            RETURNING source_record_number;
            """,
            connection,
            transaction))
        {
            await using var reader = await insertCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                insertedRecords.Add(reader.GetInt32(0));
        }

        return insertedRecords;
    }

    private (NpgsqlConnection Connection, NpgsqlTransaction Transaction)
        GetCurrentConnectionAndTransaction()
    {
        var connection = (NpgsqlConnection)_db.Database.GetDbConnection();
        var transaction = _db.Database.CurrentTransaction?.GetDbTransaction() as NpgsqlTransaction
            ?? throw new InvalidOperationException(
                "Duplicate reconciliation requires an active database transaction.");

        return (connection, transaction);
    }
}
