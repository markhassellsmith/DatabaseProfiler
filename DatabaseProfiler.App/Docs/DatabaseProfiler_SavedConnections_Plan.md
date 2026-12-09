# DatabaseProfiler — Encrypted Saved Connections Plan

## Objective

Add support for saving reusable database connection profiles so users can quickly reconnect during development and testing.

Profiles must be stored encrypted at rest in persistent Windows user data.

## Feature Summary

- Connections page will offer a list of saved connections.
- Users may still enter connection information manually (current behavior).
- A manually entered connection can be saved as a new profile after successful validation.
- Users can choose a saved profile and connect without retyping credentials.

## 1) Scope and Storage Location

Store profiles under the server host user-data root:

- `%LOCALAPPDATA%\DatabaseProfiler\Connections\users\<scope-hash>\`

`<scope-hash>` is a SHA-256 token derived from the app user scope ID so profile storage is partitioned per person without exposing identity in folder names.

Each saved profile is written as an encrypted file with an encrypted/opaque filename.

Decrypted profile contents should include:

- Profile ID
- Display name
- Metadata (created/updated timestamps)
- Encrypted connection payload

Encrypted payload should include:

- Provider type
- Server endpoint
- Authentication method
- User name
- Password

No plaintext credentials should be persisted.

Saved profiles are partitioned by app user scope:

- If the user is authenticated, scope is tied to `auth:<User.Identity.Name>`.
- If unauthenticated, scope is tied to a persistent anonymous browser cookie (`anon:<guid>`).

All scopes are still encrypted/decrypted on the server under the Windows account running DatabaseProfiler.

## 2) Encryption Approach

Reuse ASP.NET Core Data Protection already used by the app.

Implementation notes:

- Use a dedicated Data Protection purpose string for saved connections.
- Keep key ring persisted in Windows user data path.
- Wrap persisted profile ciphertext in a DPAPI `CurrentUser` envelope so files are bound to the same Windows user profile on the same machine.
- Encrypt/decrypt profile payloads only server-side.
- Fail explicitly on encryption/decryption errors.
- Never fall back to plaintext storage.

Session connection behavior remains unchanged.

## 3) Domain and Service Design

Add model/service types:

- `SavedConnectionProfile` (ID, name, timestamps)
- `SavedConnectionPayload` (provider, endpoint, auth method, username, password)
- `ISavedConnectionStore`
- `SavedConnectionStore`

Store responsibilities:

- List profiles
- Load one profile and decrypt payload
- Save new profile
- Update profile
- Delete profile
- Use atomic file write/replace
- Handle concurrent access safely

## 4) Connections Page UX Changes

Extend Connections page with:

- Saved connection selector/dropdown
- Connection profile name input (for new save)
- Action to connect using saved profile
- Action to save current validated connection as new profile
- Optional update/delete controls (initial or follow-up)

Behavior details:

- Selecting saved profile preloads non-secret fields.
- Password is never rendered into HTML.
- Connect uses decrypted credentials server-side.
- Current manual input workflow remains available.
- Validation rules remain provider-specific as implemented.
- Duplicate profile names should be handled deterministically (reject or confirm overwrite).

## 5) Security and Operational Rules

- Do not log plaintext credentials.
- Do not include credentials in exception/UI messages.
- Do not pass credentials via query strings.
- Keep encrypted profile files out of source control.
- Saved profile filenames must be encrypted/opaque so profile identity cannot be inferred from directory listing alone.
- Per-user scope folder names must remain opaque (hashed), not raw user IDs.
- Show a clear message if profile decryption fails (for example key loss).
- Do not expose encrypted blob contents in UI.

Known limitations:

- If Data Protection keys are deleted/lost for that Windows user profile, existing saved profiles may become unreadable.
- If saved profile files are copied to a different machine (or different Windows account), DPAPI unprotect will fail and profiles are intentionally unusable.
- Anonymous scope separation is browser-cookie-based; clearing that cookie creates a new anonymous scope and previous anonymous profiles are not discoverable from that browser.

## 6) Profile Operations

Initial target operations:

- Create
- List
- Load/Connect
- Delete

Potential follow-up:

- Rename profile
- Update/replace existing profile
- Last-used sorting
- Duplicate-name conflict UX improvements

## 7) Testing Strategy

Add automated tests for:

- Save/load/decrypt round-trip
- No plaintext password in persisted file
- Corrupt ciphertext/decryption failure behavior
- Missing/corrupt store file handling
- Duplicate name handling
- Atomic overwrite behavior
- Correct handoff of decrypted credentials to provider connect flow
- Provider/auth type integrity preservation
- Password absence in page model/UI outputs
- Persistence across app restart

Use provider abstractions/mocks rather than requiring live database connections.

## 8) Documentation Updates

Document in project docs:

- Saved connection workflow (save/select/connect/delete)
- Storage location path
- Encryption behavior and security boundaries
- Key-loss implications and recovery expectations

## 9) Suggested Implementation Phases

1. Configure persistent Data Protection key usage for user-data scenario.
2. Implement encrypted file-backed saved connection store.
3. Add unit tests for store behavior and security properties.
4. Add connection-page saved-profile selection/load/connect flow.
5. Add save-as-new flow after successful connection validation.
6. Add delete/update controls (if included in first release).
7. Build/test validation and manual verification across providers.

## 10) Product Decision (Initial Release)

Initial release scope:

- Support both Windows trusted authentication profiles and database user/password profiles.
- Persist `AuthenticationMethod` as a first-class saved-profile attribute.
- For Windows-auth profiles, user name/password may be empty.
- For database-auth profiles, encrypted credentials are required.

Architecture choice for multi-user web usage:

- Saved connections are separated per person by app user scope (authenticated identity when available, persistent anonymous cookie otherwise).
- Encryption keys remain server-side; client OS does not hold keys.
- This balances multi-user usability with credential isolation and server-controlled encryption boundaries.
