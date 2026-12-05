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