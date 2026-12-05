#!/usr/bin/env python3
"""Generate deterministic synthetic customer CSV data without loading it all into memory."""

from __future__ import annotations

import argparse
import csv
from datetime import date, timedelta
from pathlib import Path

HEADERS = [
    "Customer ID",
    "First Name",
    "Last Name",
    "National ID",
    "Email",
    "Phone",
    "Birth Date",
    "Created Date",
]

FIRST_NAMES = ["Ada", "Deniz", "Ece", "Mert", "Selin", "Can", "Duru", "Eren", "Elif", "Arda"]
LAST_NAMES = ["Yilmaz", "Kaya", "Demir", "Sahin", "Celik", "Aydin", "Ozdemir", "Arslan", "Dogan", "Kilic"]


def make_synthetic_national_id(seed: int) -> str:
    """Create a checksum-valid, synthetic 11-digit value for test data only."""
    digits = [int(char) for char in f"{seed:09d}"]
    if digits[0] == 0:
        raise ValueError("The first digit of the synthetic ID cannot be zero.")

    odd_sum = digits[0] + digits[2] + digits[4] + digits[6] + digits[8]
    even_sum = digits[1] + digits[3] + digits[5] + digits[7]
    tenth = ((odd_sum * 7) - even_sum) % 10
    eleventh = (sum(digits) + tenth) % 10
    return "".join(map(str, [*digits, tenth, eleventh]))


def rows(count: int, start_index: int = 1):
    base_birth_date = date(1970, 1, 1)
    for index in range(start_index, start_index + count):
        # The 9-digit seed range is intentionally bounded and each generated value is unique.
        national_id = make_synthetic_national_id(100_000_000 + index)
        birth_date = base_birth_date + timedelta(days=(index * 37) % 18_000)
        created_day = date(2024, 1, 1) + timedelta(days=index % 730)
        yield [
            f"CUST-{index:06d}",
            FIRST_NAMES[(index - 1) % len(FIRST_NAMES)],
            LAST_NAMES[((index - 1) // len(FIRST_NAMES)) % len(LAST_NAMES)],
            national_id,
            f"customer{index:06d}@example.com",
            f"+90555{index % 10_000_000:07d}",
            birth_date.isoformat(),
            f"{created_day.isoformat()}T10:30:00Z",
        ]


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--count", type=int, default=10_000, help="Number of records (default: 10000)")
    parser.add_argument(
        "--output",
        type=Path,
        default=Path("samples/customer-10000.csv"),
        help="Output CSV path (default: samples/customer-10000.csv)",
    )
    parser.add_argument(
        "--start-index",
        type=int,
        default=1,
        help="Starting customer index (default: 1)",
    )
    args = parser.parse_args()

    if args.count < 1:
        parser.error("--count must be at least 1")

    if args.start_index < 1:
        parser.error("--start-index must be at least 1")

    last_index = args.start_index + args.count - 1

    if 100_000_000 + last_index >= 1_000_000_000:
        parser.error("Requested range exceeds the available synthetic ID range")

    args.output.parent.mkdir(parents=True, exist_ok=True)
    # Rows are generated and written one at a time; memory use does not grow with --count.
    with args.output.open("w", encoding="utf-8-sig", newline="") as output_file:
        writer = csv.writer(output_file, lineterminator="\n")
        writer.writerow(HEADERS)
        writer.writerows(rows(args.count, args.start_index))

    print(f"Generated {args.count:,} records: {args.output}")


if __name__ == "__main__":
    main()
