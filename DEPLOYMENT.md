# On-Premise Deployment

This project is intended to run against the on-premise MySQL database.

## Requirements

- Windows Server or Windows workstation
- .NET 8 Runtime or SDK
- Node.js 20+
- MySQL 8 at `127.0.0.1:3306`

## Database

Connection string:

```text
Server=127.0.0.1;Port=3306;User ID=root;Password=YOUR_PASSWORD;Database=db_production_control;SslMode=None;AllowPublicKeyRetrieval=True;
```

For a **new, empty database only**, apply the bootstrap schema:

```powershell
mysql -h 127.0.0.1 -P 3306 -u root -pYOUR_PASSWORD db_production_control < database\production_control_monitoring.sql
```

For an existing database, do not run the bootstrap or old migrations blindly.
First run `database/preview_schema_check.sql` against the intended database and
compare the result with the deployed application version. The update after preview
commit `606d887` does not require a schema change if that version and its required
schema are already installed. The check is read-only and covers the group and
operator fields used by this update; it is not a complete schema audit.

Automatic schema repair at API startup is disabled by default. The legacy repair
can rename tables, update rows, and drop legacy tables or columns, so do not enable
`SchemaRepair__Enabled` on an existing database without reviewing its code and
backing up the database. Database changes must be reviewed and applied separately.

## API

The example below is for local development only. For production, use the Production
environment, HTTPS, and set `ConnectionStrings__DefaultConnection`, a unique random
`Jwt__SigningKey` (at least 32 bytes), and `Cors__AllowedOrigins__0` to the exact
frontend origin. Keep these values in the server's secret configuration, not source
control. The example development signing key must never be used in production.

The server now checks current user status and permissions for protected operations.
User and role administration and integration settings require an ADMIN account;
other write operations require the corresponding page permission, and VIEWER cannot
modify data. Existing tokens issued before this change must sign in again. Changing
a user's password invalidates that user's existing access and refresh tokens.

Login and refresh requests are limited to 10 per minute per client IP per API
instance. Forwarded headers are trusted only from known proxies; configure trusted
proxies explicitly for deployments behind a remote reverse proxy so that the limit
uses the correct client IP. Configure the allowed frontend origin when it is not
`http://localhost:3000`. Swagger is disabled by default outside development.

```powershell
$env:ASPNETCORE_ENVIRONMENT="Development"
$env:ConnectionStrings__DefaultConnection="Server=127.0.0.1;Port=3306;User ID=root;Password=YOUR_PASSWORD;Database=db_production_control;SslMode=None;AllowPublicKeyRetrieval=True;"
dotnet run --project ProductionControl.WebAPI\ProductionControl.WebAPI.csproj --urls http://localhost:5241
```

Swagger:

```text
http://localhost:5241/swagger
```

## Frontend

```powershell
Set-Location Frontend
npm install
$env:NEXT_PUBLIC_API_BASE_URL="http://localhost:5241"
npm run dev
```

Open:

```text
http://localhost:3000
```
