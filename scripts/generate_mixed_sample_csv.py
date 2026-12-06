#!/usr/bin/env python3
"""Create 10,000 rows: 9,700 valid, 150 validation failures, 150 duplicates."""
import argparse, csv
from pathlib import Path
from generate_sample_csv import HEADERS, rows

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", type=Path, default=Path("samples/customer-10000-mixed.csv"))
    parser.add_argument("--start-index", type=int, default=200000,
                        help="First customer index of the valid rows (default: 200000)")
    args = parser.parse_args()
    args.output.parent.mkdir(parents=True, exist_ok=True)
    valid = list(rows(9700, args.start_index))
    with args.output.open("w", encoding="utf-8-sig", newline="") as stream:
        writer = csv.writer(stream, lineterminator="\n")
        writer.writerow(HEADERS)
        writer.writerows(valid)
        # Exact key collisions against earlier rows in this same file.
        writer.writerows(valid[:150])
        # Deliberately invalid email addresses; all other fields remain syntactically valid.
        for row in rows(150, args.start_index + len(valid)):
            row[4] = "not-an-email"
            writer.writerow(row)
    print(f"Generated 10,000 mixed test records: {args.output}")

if __name__ == "__main__": main()