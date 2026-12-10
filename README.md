# Production Control Monitoring System

Basic production control system for **PT YKK AP Indonesia**, adapted from the
Production Control domain.

## Included modules

- JWT login with the existing authentication flow
- Production dashboard and daily achievement
- PIC ID card verification
- Cutting list master data
- Production work order control
- Start, output update, and complete workflow
- Production activity log
- MySQL schema and demo data

## Default demo access

```text
Username: admin
Password: admin123
```

Demo PIC card:

```text
YKK-PIC-0001
```

## Database

MySQL 8 is required. From the repository root, run:

```powershell
mysql -u root -p -e "source database/production_control_monitoring.sql"
```

The script creates `db_production_control`, the login user, production tables,
and starter records. The production-only migration is also available at:

```text
ProductionControl/ProductionControl.Persistence/Migrations/20260707_001_production_control_monitoring.sql
```

## Run locally

API:

```powershell
$env:ConnectionStrings__DefaultConnection="Server=127.0.0.1;Port=3306;User ID=root;Password=root_native;Database=db_production_control;SslMode=None;AllowPublicKeyRetrieval=True;"
dotnet run --project ProductionControl.WebAPI\ProductionControl.WebAPI.csproj
```

Frontend, in another terminal:

```powershell
Set-Location Frontend
npm install
$env:NEXT_PUBLIC_API_BASE_URL="http://localhost:5241"
npm run dev
```

Open `http://localhost:3000`.

## Core API

Core endpoints:

- `GET /api/production/dashboard`
- `GET|POST /api/production/work-orders`
- `POST /api/production/work-orders/scan`
- `POST /api/production/work-orders/{id}/scan-pic`
- `POST /api/production/work-orders/{id}/operators/{operatorId}/remove`
- `POST /api/production/work-orders/{id}/start`
- `POST /api/production/work-orders/{id}/finish`
- `POST /api/production/work-orders/{id}/cancel-finish`
- `GET|POST /api/production/cutting-lists`
- `GET /api/production/pic-cards`
- `GET /api/production/activity-logs`


## Line → Area → Grup (2026-12-09)

Line produksi disimpan dalam `production_lines`, dengan data awal **LINE 1** dan **LINE 2**.
Tabel/API lama `line_master` tetap berarti **Area**. Kolom tambahan `parent_line_id`
menghubungkan Area ke Line; ID Area, relasi Grup, dan work order lama dipertahankan.
Area No dan nama Area boleh sama pada Line berbeda; Group Code boleh sama pada Area berbeda.

Langkah admin setelah pembaruan:

1. Buka **Area Master**, edit Area lama, lalu pilih Line yang sesuai. Area lama awalnya
   berstatus **Line belum diisi** dan tetap dapat dipakai; tidak ada pemetaan otomatis.
2. Jika Assy Outer ada pada dua Line, gunakan dua entri Area, misalnya
   `L1-ASSY` / Assy Outer / LINE 1 dan `L2-ASSY` / Assy Outer / LINE 2.
   Cukup petakan entri lama ke salah satu Line dan buat entri baru untuk Line lainnya.
3. Di **Group Master**, pilih Line lalu Area yang sesuai. Grup lama tetap terhubung ke
   Area lamanya; buat atau pindahkan Grup sesuai pemetaan yang dikonfirmasi user.
   Gunakan kode Grup berbeda jika Grup baru memiliki nama yang sama.

Jika `SchemaRepair:Enabled` bernilai `true`, saat API dimulai schema repair menambahkan
tabel, kolom, foreign key, serta index nama Area per Line secara idempotent. Jika fitur
ini nonaktif (default), jalankan migrasi manual:
`ProductionControl/ProductionControl.Persistence/Migrations/20261209_001_line_area_hierarchy.sql`.
Jalankan migrasi sebelum frontend/backend baru digunakan bersama. API lama yang tidak
mengirim `parent_line_id` saat update tetap mempertahankan Line; `null` eksplisit mengosongkannya.
Line pada tampilan work order mengikuti pemetaan Area saat ini, bukan snapshot historis.

Pemeriksaan integrasi menggunakan MySQL lokal dan database sementara terpisah:
set environment variable `LINE_TEST_MYSQL` ke koneksi lokal dengan izin CREATE DATABASE,
lalu jalankan `dotnet run --project tools/LineHierarchyChecks/LineHierarchyChecks.csproj`
dari root repo. Pemeriksaan mencakup migrasi berulang, referensi lama, nama Area lintas
Line, penolakan duplikat/Line tidak valid, dan kompatibilitas payload lama.


## Work order berdasarkan Lot dan Line

Lot dan Order No yang sama dapat memiliki work order terpisah pada Line berbeda,
misalnya `L1 261029A048` dan `L2 261029A048`. Status, Group, operator, dan riwayat
masing-masing work order terpisah. Scan ulang Lot dan Line yang sama menemukan
work order yang sama. Jika scan tanpa kode Line menghasilkan lebih dari satu Line,
aplikasi meminta barcode yang menyertakan Line; jangan menebak Line secara otomatis.
Nilai Line pada barcode adalah field `LINE` Shiage (L1/L2), terpisah dari pilihan
Line Master yang menjadi induk Area pada Workstation.

Pada database yang sudah ada, backup dan periksa skema sebelum menjalankan
`ProductionControl/ProductionControl.Persistence/Migrations/20261210_001_work_order_lot_per_line.sql`.
Migrasi mengisi `lot_identity` dari Lot yang ada, menambahkan unique index untuk
Line + Lot serta Line + Order No, dan menghapus unique index Order No tunggal.
Migrasi tidak mengubah ID, Line, status, atau riwayat yang ada. Sebelum menjalankan,
periksa adanya duplikat Lot + Line, foreign key ke `order_number`, panjang/tipe kolom,
dan indeks yang sudah ada. Hentikan jika ada konflik. DDL MySQL melakukan implicit
commit; jika gagal, periksa status setiap langkah sebelum mengulang atau memulihkan
backup. Jalankan saat proses scan dihentikan dan deploy backend baru sesudah migrasi.

Pengujian MySQL terisolasi: atur `LOT_LINE_TEST_MYSQL` ke koneksi MySQL lokal dengan
izin membuat database sementara, lalu jalankan `dotnet run --project tools/LotLineChecks`.
Tes menggunakan respons Shiage tiruan dan membersihkan database sementara.

## Area No per Line

Untuk database existing, backup dan lakukan preflight sebelum menjalankan migrasi
`ProductionControl/ProductionControl.Persistence/Migrations/20261210_002_area_code_per_line.sql`.
Periksa duplikat `(parent_line_id, line_no)` termasuk Area tanpa Line, dan periksa
foreign key eksternal yang mengacu pada `line_master.line_no`. Jangan jalankan jika
ada konflik. Migrasi mengubah indeks, bukan ID atau relasi Area, Group, dan Work Order.
MySQL DDL melakukan implicit commit; hentikan penulisan selama migrasi dan verifikasi
setiap langkah jika terjadi kegagalan. MySQL memperbolehkan nilai NULL berulang pada
indeks unik; API tetap memeriksa duplikasi Area yang belum memiliki Line.

## Group Code per Area

Backup dan periksa duplikat `(area_master_id, group_code)` serta foreign key atau
integrasi eksternal yang bergantung pada `group_code` sebelum menjalankan migrasi
`ProductionControl/ProductionControl.Persistence/Migrations/20261210_003_group_code_per_area.sql`.
Migrasi hanya mengubah indeks, mempertahankan ID Group serta seluruh referensi.
Jika ada konflik, hentikan dan jangan hapus atau gabungkan data secara otomatis.
