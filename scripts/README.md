# Scripts

## Generating synthetic customer CSV files

The Python 3 standard library is enough; no extra packages need to be installed. By default, the script generates the 10,000-row `samples/customer-10000.csv` file:

```powershell
python scripts/generate_sample_csv.py
```

You can change the record count and the output path:

```powershell
python scripts/generate_sample_csv.py --count 100000 --output data/customer-100000.csv
```

Running the script repeatedly with the same parameters produces the same records, so importing the same file twice reports every row as a duplicate. Use `--start-index` to generate a different set of customers (see `python scripts/generate_sample_csv.py --help`).

Generation is streaming: rows are created one at a time and written to the CSV, and all records are not kept in memory. Do not add large test files to the `samples/` folder; use the temporary `data/` directory. `data/` is ignored by Git.

## EF Core migrations

The schema is generated with `dotnet ef` migrations. If the tool is installed, the migration is created with:

```powershell
dotnet ef migrations add InitialCreate --project src/YuiImport.Infrastructure --startup-project src/YuiImport.Api --output-dir Persistence/Migrations
```

The connection string is read from an environment variable. The password is not written into the script.
## Security configuration

Generate a random JWT signing key and PBKDF2-SHA256 hashes for Admin, Importer, and Reader passwords:

```powershell
python scripts/generate_auth_secrets.py
```

Copy the output into the local `.env` file. The script prompts for passwords without echoing them. Never commit `.env` or share its contents.

## Mixed validation and duplicate fixture

Generate the controlled 10,000-row file used to demonstrate all three result counters:

```powershell
python scripts/generate_mixed_sample_csv.py
```

It contains 9,700 valid rows, 150 in-file duplicate rows, and 150 invalid-email rows.
