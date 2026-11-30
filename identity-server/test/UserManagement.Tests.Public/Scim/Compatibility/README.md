# Identity provider payloads for the SCIM server

One JSON file per request and response that Microsoft Entra ID or Okta sends to a SCIM service provider. Each file names its primary source. The files are meant to drive replay tests for the SCIM server of Duende User Management: a test posts `request`, then checks the server answered what `expect` says. `EntraTests` and `OktaTests` replay them.

There are 45 fixtures: 17 from the Entra tutorial, 8 from the Entra compatibility document and 20 from the Okta reference.

`OktaSpecTests` covers a separate source: the 12 enabled HTTP requests in [Okta's SCIM 2.0 SPEC suite](https://developer.okta.com/standards/SCIM/SCIMFiles/Okta-SCIM-20-SPEC-Test.json). The tests use the default SCIM user schema and local SQLite storage. They use fixed profiles in place of the [initial script's generated values](https://developer.okta.com/standards/SCIM/SCIMFiles/Initial_Script_Spec.txt), preserving the relationship between the username, work email and uppercase lookup. They check the Groups response contract, not the hosted suite's latency threshold. No Runscope or Okta account is required.

## File format

```json
{
  "source":   { "url": "...#anchor", "raw": "<file that was fetched>", "section": "<heading>", "licence": "MIT | rewritten" },
  "scenario": "One plain sentence.",
  "request":  { "method": "...", "path": "...", "headers": { }, "body": { } },
  "response": { "status": 201, "body": { } },
  "expect":   { "status": 201, "fields": { "$.id": "<present>" }, "notes": "..." }
}
```

- `expect.status` is an integer, or an array of integers when the identity provider works with several (a test passes on any of them). Entra group PATCH uses `[200, 204]`: RFC 7644 3.5.2 allows both, and Microsoft advises 204 (Entra tutorial), so check with a real tenant. Every Okta PATCH recording also uses `[200, 204]`: Okta's reference says a PATCH may also answer 204 with no body. When the answer is 204 with no body, the `fields` checks are skipped; the stored-state checks still run.
- `response` is the example in the source. It is `null` when the source gives none (the compatibility document and Okta list requests).
- `expect` is what the identity provider relies on. A test must never compare bytes. `fields` keys are JSON paths into the response body. Values are literals, or a marker: `<present>` (attribute exists and is not null, an empty string, an empty array or an empty object), `<integer>`, `<array>`, `<absent>`.
- Paths are as the source prints them. Entra prints some query strings unencoded (`filter=userName eq "x"`); a real client sends them URL-encoded. Okta paths keep the `/scim/v2` prefix; a replay test must map that to the route of the server under test.

## Sources, licences and credit

| Source | Fixtures | Licence | How the values are used |
|---|---|---|---|
| [Entra tutorial](https://github.com/MicrosoftDocs/entra-docs/blob/main/docs/identity/app-provisioning/use-scim-to-provision-users-and-groups.md) | `Entra/` (not `-legacy`, `-flagged`) | MIT | JSON copied verbatim. |
| [Entra compatibility document](https://github.com/MicrosoftDocs/entra-docs/blob/main/docs/identity/app-provisioning/application-provisioning-config-problem-scim-compatibility.md) | `Entra/*-legacy.json`, `Entra/*-flagged.json` | MIT | Request bodies copied verbatim. Document gives no response and no path: `response` is `null`, `expect` is ours from RFC 7644 and says so in `notes`. |
| [Okta SCIM 2.0 reference](https://github.com/okta/okta-developer-docs/blob/master/packages/%40okta/vuepress-site/docs/reference/scim/scim-20/index.md) | `Okta/` | none stated, treated as all rights reserved | Shape only. See the next section. |

Credit lines:

- Entra examples: from MicrosoftDocs/entra-docs, Copyright (c) Microsoft Corporation, MIT License.
- Okta: no Okta text or sample value is included. The shapes follow the public Okta SCIM 2.0 reference at https://developer.okta.com/docs/reference/scim/scim-20/.
- Okta moved that page to https://developer.okta.com/docs/api/openapi/okta-scim/guides/scim-20/; the old URL now shows a stub. The Okta recordings were checked against the old reference text, which the `okta-developer-docs` repository still holds in an HTML comment in `packages/@okta/vuepress-site/docs/reference/scim/scim-20/index.md`.

Only the JSON examples are reused. No prose from any of the sources is copied. Other libraries (elimity-com/scim, python-scim/scim2-server, Captain-P-Goldfish/SCIM-SDK) were read for ideas only; nothing from them is copied.

## Okta: shape stays, values change

For every Okta fixture the following equals the source: HTTP method, path template, request header names and values, status code, the set of JSON keys at every depth, array lengths, numbers and booleans, `op` values, `path` values (with the quoted id replaced by a placeholder), `schemas` URNs and `type` values. Every other string value (names, emails, ids, externalIds, passwords, group names, dates, versions, locale, userType) is ours. The cast is Aino Virtanen (`aino.virtanen@example.test`), the group "Engineering Pushed" and generated GUIDs.

## Checked against the sources

On 24 November 2026 every fixture was checked against its source the Entra request and response JSON appear in the cited section, and the Okta fixtures keep the source's method, path, headers, status and JSON shape with none of Okta's sample values. The source JSON had typos (trailing commas, a missing comma, raw line breaks in strings); the fixtures hold the repaired JSON.

The `expect.fields` values for Entra and Okta are our reading of the examples, and the meaning of `<present>` and the other markers is ours.

## Fixtures

### Entra: tutorial

| File | Section | Request | Expected status |
|---|---|---|---|
| [groups-create.json](Entra/groups-create.json) | Create Group | `POST /Groups` | 201 |
| [groups-delete.json](Entra/groups-delete.json) | Delete Group | `DELETE /Groups/cdb1ce18f65944079d37` | 204 |
| [groups-get-by-displayname.json](Entra/groups-get-by-displayname.json) | Get Group by displayName | `GET /Groups?excludedAttributes=members&filter=displayName eq "displayName"` | 200 |
| [groups-get.json](Entra/groups-get.json) | Get Group | `GET /Groups/40734ae655284ad3abcc?excludedAttributes=members` | 200 |
| [groups-patch-add-member.json](Entra/groups-patch-add-member.json) | Update Group [Add Members] | `PATCH /Groups/a99962b9f99d4c4fac67` | 200 or 204 |
| [groups-patch-nonmember.json](Entra/groups-patch-nonmember.json) | Update Group [Non-member attributes] | `PATCH /Groups/fa2ce26709934589afc5` | 200 or 204 |
| [groups-patch-remove-member.json](Entra/groups-patch-remove-member.json) | Update Group [Remove Members] | `PATCH /Groups/a99962b9f99d4c4fac67` | 200 or 204 |
| [schemas-discover.json](Entra/schemas-discover.json) | Discover schema | `GET /Schemas` | 200 |
| [users-create.json](Entra/users-create.json) | Create User | `POST /Users` | 201 |
| [users-delete.json](Entra/users-delete.json) | Delete User | `DELETE /Users/5171a35d82074e068ce2` | 204 |
| [users-get-by-query.json](Entra/users-get-by-query.json) | Get User by query | `GET /Users?filter=userName eq "Test_User_00aa00aa-bb11-cc22-dd33-44ee44ee44ee"` | 200 |
| [users-get-not-found.json](Entra/users-get-not-found.json) | Get User | `GET /Users/5171a35d82074e068ce2` | 404 |
| [users-get.json](Entra/users-get.json) | Get User | `GET /Users/5d48a0a8e9f04aa38008` | 200 |
| [users-patch-disable.json](Entra/users-patch-disable.json) | Disable User | `PATCH /Users/5171a35d82074e068ce2` | 200 |
| [users-patch-multivalued.json](Entra/users-patch-multivalued.json) | Update User [Multi-valued properties] | `PATCH /Users/6764549bef60420686bc` | 200 |
| [users-patch-singlevalued.json](Entra/users-patch-singlevalued.json) | Update User [Single-valued properties] | `PATCH /Users/5171a35d82074e068ce2` | 200 |
| [users-query-zero-results.json](Entra/users-query-zero-results.json) | Get User by query - Zero results | `GET /Users?filter=userName eq "non-existent user"` | 200 |

### Entra: compatibility document (flag `aadOptscim062020`)

Each pair shows the request before the flag (`-legacy`) and with the flag (`-flagged`). Paths and statuses are ours.

| File | Section | Request | Expected status |
|---|---|---|---|
| [groups-patch-remove-member-flagged.json](Entra/groups-patch-remove-member-flagged.json) | Flags to alter the SCIM behavior | `PATCH /Groups/{id}` | 200 or 204 |
| [groups-patch-remove-member-legacy.json](Entra/groups-patch-remove-member-legacy.json) | Flags to alter the SCIM behavior | `PATCH /Groups/{id}` | 200 or 204 |
| [users-patch-add-nickname-flagged.json](Entra/users-patch-add-nickname-flagged.json) | Flags to alter the SCIM behavior | `PATCH /Users/{id}` | 200 |
| [users-patch-add-nickname-legacy.json](Entra/users-patch-add-nickname-legacy.json) | Flags to alter the SCIM behavior | `PATCH /Users/{id}` | 200 |
| [users-patch-disable-flagged.json](Entra/users-patch-disable-flagged.json) | Flags to alter the SCIM behavior | `PATCH /Users/{id}` | 200 |
| [users-patch-disable-legacy.json](Entra/users-patch-disable-legacy.json) | Flags to alter the SCIM behavior | `PATCH /Users/{id}` | 200 |
| [users-patch-replace-multiple-flagged.json](Entra/users-patch-replace-multiple-flagged.json) | Flags to alter the SCIM behavior | `PATCH /Users/{id}` | 200 |
| [users-patch-replace-multiple-legacy.json](Entra/users-patch-replace-multiple-legacy.json) | Flags to alter the SCIM behavior | `PATCH /Users/{id}` | 200 |

### Okta

| File | Section | Request | Expected status |
|---|---|---|---|
| [groups-create.json](Okta/groups-create.json) | Create Groups | `POST /scim/v2/Groups` | 201 |
| [groups-delete.json](Okta/groups-delete.json) | Delete a specific Group | `DELETE /scim/v2/Groups/3d8f5c1e-62a7-4b19-8e04-b7a9f6d2c350` | 204 |
| [groups-find-by-displayname-empty.json](Okta/groups-find-by-displayname-empty.json) | Retrieve Groups | `GET /scim/v2/Groups?filter=displayName%20eq%20%22Engineering%20Pushed%22&startIndex=1&count=100` | 200 |
| [groups-find-by-displayname-match.json](Okta/groups-find-by-displayname-match.json) | Retrieve Groups | `GET /scim/v2/Groups?filter=displayName%20eq%20%22Engineering%20Pushed%22&startIndex=1&count=100` | 200 |
| [groups-get.json](Okta/groups-get.json) | Retrieve specific Groups | `GET /scim/v2/Groups/3d8f5c1e-62a7-4b19-8e04-b7a9f6d2c350` | 200 |
| [groups-list.json](Okta/groups-list.json) | Retrieve Groups | `GET /scim/v2/Groups?startIndex=1&count=100` | 200 |
| [groups-patch-membership.json](Okta/groups-patch-membership.json) | Update specific Group membership | `PATCH /scim/v2/Groups/3d8f5c1e-62a7-4b19-8e04-b7a9f6d2c350` | 200 or 204 |
| [groups-patch-rename.json](Okta/groups-patch-rename.json) | Update a specific Group name | `PATCH /scim/v2/Groups/3d8f5c1e-62a7-4b19-8e04-b7a9f6d2c350` | 200 or 204 |
| [groups-patch-replace-members.json](Okta/groups-patch-replace-members.json) | Update specific Group membership | `PATCH /scim/v2/Groups/3d8f5c1e-62a7-4b19-8e04-b7a9f6d2c350` | 200 or 204 |
| [groups-put-membership.json](Okta/groups-put-membership.json) | Update specific Group membership | `PUT /scim/v2/Groups/3d8f5c1e-62a7-4b19-8e04-b7a9f6d2c350` | 200 |
| [users-create-conflict.json](Okta/users-create-conflict.json) | Create the User | `POST /scim/v2/Users` | 409 |
| [users-create-without-external-id.json](Okta/users-create-without-external-id.json) | Create the User | `POST /scim/v2/Users` | 201 |
| [users-create.json](Okta/users-create.json) | Create the User | `POST /scim/v2/Users` | 201 |
| [users-find-by-username-empty.json](Okta/users-find-by-username-empty.json) | Determine if the User already exists | `GET /scim/v2/Users?filter=userName%20eq%20%22aino.virtanen%40example.test%22&startIndex=1&count=100` | 200 |
| [users-find-by-username-match.json](Okta/users-find-by-username-match.json) | Determine if the User already exists | `GET /scim/v2/Users?filter=userName%20eq%20%22aino.virtanen%40example.test%22&startIndex=1&count=100` | 200 |
| [users-get-before-update.json](Okta/users-get-before-update.json) | Retrieve the User | `GET /scim/v2/Users/7e3c1b5a-9d42-4f08-a6b1-c0d5e8f21a47` | 200 |
| [users-get.json](Okta/users-get.json) | Retrieve a specific User | `GET /scim/v2/Users/7e3c1b5a-9d42-4f08-a6b1-c0d5e8f21a47` | 200 |
| [users-list.json](Okta/users-list.json) | Retrieve Users | `GET /scim/v2/Users?startIndex=1&count=100` | 200 |
| [users-patch-deactivate.json](Okta/users-patch-deactivate.json) | Update a specific User (PATCH) | `PATCH /scim/v2/Users/7e3c1b5a-9d42-4f08-a6b1-c0d5e8f21a47` | 200 or 204 |
| [users-put.json](Okta/users-put.json) | Update the User | `PUT /scim/v2/Users/7e3c1b5a-9d42-4f08-a6b1-c0d5e8f21a47` | 200 |

## Gaps

Scenarios that other libraries test or that are known quirks, with no vendor source in this catalogue. Each needs a fixture written by us (`source.licence` "ours") or a decision to skip it.

1. **Operation names in other letter casing** (`ADD`, `REMOVE`). No Entra or Okta document shows them. Entra shows capitalised `Add`, `Replace`, `Remove` and Okta shows lower case; we have both.
2. **Remove several members in one operation** as `members[value eq "a" or value eq "b"]`. The Java SDK rewrites a `Remove` with several values to this path. No vendor sample.
3. **Remove with a filter on a sub-attribute** of another multi-valued attribute (for example `emails[type eq "work"]`). Only `members[value eq "..."]` has a vendor sample.
4. **Entra manager as a bare string** (`path` is the enterprise `manager` attribute, `value` is `"271"`), and **extension values as nested objects** (`{"urn:...:User": {"manager": ...}}`). The flagged compatibility sample shows only dotted keys (`name.givenName`, `urn:...:User:employeeNumber`) in a pathless `replace`. The Java SDK has rebuilder tests for both (the manager test was read, the nested-object test only by its name).
5. **JSON inside a string** as a sub-attribute value (`{"value": "{\"display\":\"...\"}"}`). Java SDK `MsAzurePatchValueSubAttributeRebuilder` tests. No vendor sample.
6. **Okta Runscope checks** from python-scim/scim2-server `test_okta.py`: unfiltered `GET /Users?count=1&startIndex=1`; a `userName eq` filter in a different letter case must still match; an unknown user id returns 404 with `detail` and `status` as the string `"404"`. The Okta reference we use shows the filter and the 404 only with other values and an integer `status`.
7. **Okta empty list with `Resources: null`** and a filter encoded with `+` for spaces (elimity-com/scim `okta/user_exists.json`). Our Okta samples use `%20` and `[]`.
8. **Okta activate and password sync PATCH.** The Okta reference says PATCH is used to activate a user and to sync the password, but shows only the deactivate request. We have no source shape for `active: true` or for a password replace.
9. **Entra queries by `emails[type eq "work"]` or `externalId`.** The tutorial says to support them but shows only `userName` and `displayName` filters.
10. **Entra paging.** The tutorial responses carry `startIndex` and `itemsPerPage` 20, but no request with `startIndex` or `count`.
11. **Entra user PATCH returning 204** instead of a body. The tutorial shows 204 only for groups.
12. **Quirks inside the sources themselves:** the Entra "Disable User" response has `meta.resourceType` set to `Users` and an id that does not match the request path; Entra shows `status` as the string `"404"`, Okta as the integer `404`.
13. **Concurrency headers** (`If-Match`, `ETag`) are covered by python-scim/scim2-server (``test_etags.py``, not read) but neither identity provider documents sending them.
