# Local AD sign-in

Run the portal with `dotnet run --launch-profile https` and open
`https://localhost:7247`. Sign in with a PBB AD username, `PBB\username`, or
full UPN.

The development settings point to `pbb.pbg.my:389`. DirectoryEntry uses
Windows secure authentication with LDAP signing and sealing; it does not fall
back to an unprotected simple bind. The AD server and domain policies must
support signing and sealing. Configure the host, port, NetBIOS domain and search base under `ActiveDirectory`
in `appsettings.Development.json` or environment variables.

The signed-in AD account must have a unique, readable `employeeID` of at most
20 characters, and the authenticated account must be able to search the
configured base. AD administrators must enforce employeeID uniqueness across
the directory; the application can check only entries visible to that account.
Credentials are validated separately with a signed and sealed LDAP Negotiate
bind for the account found by DirectorySearcher. DirectoryEntry binding alone
is not used to validate passwords.

HR profile integration is not implemented. Sign-in is development-only, and
registration is blocked because eligibility cannot be verified. The portal
refuses to start outside Development until the real HR integration is ready.
Do not put passwords in configuration or source control.
