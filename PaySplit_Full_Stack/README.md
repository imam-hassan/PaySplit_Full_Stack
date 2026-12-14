# PaySplit: full stack

| Folder | What it is |
|---|---|
| `paysplit-backend/` | ASP.NET Core (.NET 10) API: EF Core + SQLite, Identity + JWT, Dojah KYC, Monnify payments. See its README. |
| `paysplit-web/` | React + Vite + TypeScript front end. See its README. |
| `postman/` | Postman collection with every API request, in test order. |
| `screenshots/` | Renders of the login and create-account modals. |

## Quick start

You need the .NET 10 SDK and Node.js 20+.

**1. API** (terminal 1)
```bash
cd paysplit-backend/src/PaySplit.Api
# Your sandbox keys are in appsettings.Local.json (git-ignored). Check the Dojah AppId there.
dotnet run --launch-profile http        # http://localhost:5080  (health: /health)
```

**2. Web** (terminal 2)
```bash
cd paysplit-web
npm install
npm run dev                             # http://localhost:5173
```

**3. Try it**
1. Open http://localhost:5173 and click Get Started.
2. Enter the 6-digit code. With `Email:Mode=Log` it's printed in the API terminal.
3. Complete KYC with BVN 22222222222 and a selfie.
4. Add a wallet and a beneficiary, then create rules.
5. Send money to your account number with the Monnify simulator, then click **Check for new payments**.

**Admin:** http://localhost:5173/admin/login, with the email and password from `appsettings.Local.json`.

## If you ran an older version before
Delete `paysplit-backend/src/PaySplit.Api/data/paysplit.db*` once. The database layout changed. To avoid this in future, create migrations once:
```bash
dotnet tool install --global dotnet-ef
dotnet ef migrations add InitialCreate
```
