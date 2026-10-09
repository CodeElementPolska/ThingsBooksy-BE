# Quickstart — verifying 017 by hand

Prerequisite: reset the development database after pulling this story, because the copy tables are recreated empty (DEC-7). Then run `wsl docker compose down -v && wsl docker compose up --build`. App: `localhost:8080`, Swagger: `localhost:8080/swagger`.

1. **Nothing lost (AC-1, AC-9a).** Sign up a new user (`POST /users/sign-up`). Stop the app container immediately (`wsl docker compose stop app` or the equivalent service name) and start it again. As a group owner, add the new user by e-mail (`POST /management-groups/{id}/members`). Expected: success within 10 s of the start.
2. **Created group can get schemas (AC-9b).** Create a group and, within 10 s, create a schema in it (`POST /resources/schemas`). Expected: 201.
3. **Member reads resources (AC-9c).** Add a member, sign in as the member, and call `GET /resources/schemas?groupId=…`. Expected: 200 within 10 s.
4. **Removal blocks access (AC-8, AC-12).** As the owner, remove the member. Within 10 s the member's `GET /resources/schemas?groupId=…` gives 403 `resources_forbidden` "Access to this group is forbidden.". The owner still sees every schema (AC-13).
5. **Re-add (AC-15).** Add the same person again. Within 10 s their read gives 200 again.
6. **Inspect delivery state.** In `psql`, `select "Id","Attempts","ProcessedAt","FailedAt" from resources."Inbox" order by "ReceivedAt" desc limit 5;` shows processed rows, and `select * from management_groups."Outbox" where "SentAt" is null;` is empty after a few seconds.
7. **Configuration (AC-10).** `appsettings.json` has `"outbox": { "enabled": true, … }`, and no other shipped file overrides it.

Parking (AC-5/AC-6) and out-of-order delivery (AC-14) can only be reproduced by the integration tests, because they need test-only failure injection.
