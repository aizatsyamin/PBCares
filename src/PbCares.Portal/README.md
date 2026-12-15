# Local AD sign-in

Run the portal with `dotnet run --launch-profile https` and open
`https://localhost:7247`. Sign in with an AD username or full UPN; a username
without a suffix uses the configured UPN suffix.

The development settings point to `pbb.pbg.my:389` and require LDAP StartTLS
before credentials are sent. The machine running the portal must be able to
reach AD and trust the server certificate. Confirm StartTLS support and the
certificate with the AD administrator; there is no unencrypted fallback.
Configure the host, port, UPN suffix and search base under `ActiveDirectory`
in `appsettings.Development.json` or environment variables.

The signed-in AD account must have a unique, readable `employeeID` of at most
20 characters, and the authenticated account must be able to search the
configured base. AD administrators must enforce employeeID uniqueness across
the directory; the application can check only entries visible to that account.

HR profile integration is not implemented. Sign-in is development-only, and
registration is blocked because eligibility cannot be verified. The portal
refuses to start outside Development until the real HR integration is ready.
Do not put passwords in configuration or source control.
