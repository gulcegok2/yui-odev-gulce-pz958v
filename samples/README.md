# Sample files

`customer-10000.csv` contains 10,000 synthetic customer rows generated for quickly trying out the import flow. It contains no data about real people; the email addresses use the `example.com` domain.

The CSV headers and date formats conform to the API contract. The file contains synthetic ID numbers with a valid format, unique customer codes, and contact details for testing purposes.

When more data is needed, you can regenerate the CSV with the script below. The script does not accumulate rows in memory; it creates each row and writes it directly to the file. For large performance tests, use a temporary output path instead of committing 1 million rows into `samples/`:

```powershell
python scripts/generate_sample_csv.py --count 10000 --output samples/customer-10000.csv
python scripts/generate_sample_csv.py --count 1000000 --output data/customers-1000000.csv
```

The generated files are synthetic and must not be used as real customer data.

For a controlled mixed scenario (9,700 valid rows, 150 validation failures, 150 in-file duplicates), run `python scripts/generate_mixed_sample_csv.py`. The generated file is `samples/customer-10000-mixed.csv`.
