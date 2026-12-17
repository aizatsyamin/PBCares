# Local AD sign-in

Run the portal with `dotnet run --launch-profile https` and open
`https://localhost:7247`. Sign in with a PBB AD username, `PBB\username`, or
full UPN.

Configure the host, port, NetBIOS domain and search base under `ActiveDirectory`
in `appsettings.Development.json` or environment variables. The development
settings default to `pbb.pbg.my:389`. Port 389 uses Windows secure
authentication with LDAP signing and sealing; the AD server and domain policies
must support them. To use LDAPS, set `ActiveDirectory:Port` to `636`. Both the
directory search and credential check then use TLS. The server must have a valid
certificate trusted by the portal host and matching the configured hostname.
Other ports retain the signed and sealed LDAP behavior.

The portal does not automatically switch ports or fall back to an unprotected
simple bind. Ensure the selected port is reachable and the server supports the
corresponding security mode.

The signed-in AD account must have a unique, readable `employeeID` of at most
20 characters, and the authenticated account must be able to search the
configured base. AD administrators must enforce employeeID uniqueness across
the directory; the application can check only entries visible to that account.
Credentials are validated separately with an LDAP Negotiate bind for the
account found by DirectorySearcher, using the same transport security as the
search. DirectoryEntry binding alone is not used to validate passwords.

HR profile integration is not implemented. Signed-in AD users can register for
events without active eligibility rules. The registration stores their AD staff
ID and display name; unavailable HR fields are stored as NULL. Restricted
events remain blocked until eligibility can be verified. No schema change is
needed for the supplied database. The portal refuses to start outside
Development until the real HR integration is ready. Do not put passwords in
configuration or source control.

## Local font

Place the variable-weight Montserrat font at
`wwwroot/fonts/Montserrat-VariableFont_wght.ttf` and rebuild the portal. Until
the file is present, the portal uses a system font.

Published event cards and details display database banners on demand. Missing,
incomplete or incorrectly encoded banners use the existing category image.
Supported formats are JPEG, PNG, GIF, WebP, AVIF, BMP, APNG and ICO; unsupported
formats also use the category image.
