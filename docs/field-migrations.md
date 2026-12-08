# Field-version migrations

[العربية](field-migrations.ar.md)

When DynamicFields publishes a new version of a field with a `migration` spec (proposal #22: rename, move, set a
default, drop, split, convert), Content can move the values its tenant stores to that version. The spec model and the
pure apply functions come from `soft.square.net.DynamicFields.Contracts` (`FieldMigration`); Content runs them per tenant.

## How a run goes

An admin with `content.manage` for the whole tenant starts it on **Contents Management → Field migrations**
(`/contents/field-migrations`), or through the API:

| Endpoint | What it does |
| --- | --- |
| `GET /api/content/field-migrations` | The fields the tenant's posts (their kind) and shared contents are made with, the versions stored, DynamicFields' newest version, and each field's last run. |
| `POST /api/content/field-migrations/{field}/dry-run` | Every published version of the field that carries a spec, oldest first: DynamicFields' check of it (`migration/dry-run?to=n`), tried on up to 50 real values of the tenant stored at the version it starts from, and on the values an earlier step migrated. Nothing is stored. |
| `POST /api/content/field-migrations/{field}/run` | A dry run first: any problem stops the run before anything changes (`stopped`). Then every shared content and every post, 100 per save. |

1. Every node of the field moves through the chain of specs (v1 → v2 → v3), wherever it sits in the tree, with
   `FieldMigration.ApplyTree`. A version published without a spec stops the chain.
2. A changed **content** gets a new revision (`ContentRevision`); it stays accepted when its last revision was. A post
   pinned to an older revision keeps that pin.
3. A changed **post** (its root, or the contents its working document holds) keeps two working revisions: its state
   before (`before migration`) and after (`values migrated`). Its version counts up, so an editor holding the old values
   cannot save them over the new ones. Its translations follow their keys (`FieldMigration.MigratedKey`); a dropped or
   split key's translation goes.
4. The live version is not touched: readers get the migrated values with the next publication.
5. A step that wraps children (`wrap`, the body upgrade) is left to the body migration (`POST /body-migration`); values
   below it wait and are counted as such.

## Report, resume and idempotence

A run is a row of `field_migration_runs`: its field and target version, the dry run it started with, posts and contents
scanned and changed, and the first 100 warnings (a value left where it was because the target was taken, a list cut, ...).
Each batch saves the row with its place, so a run that stops half way (`running`) goes on from there when started again.
A migrated value is at the new version, so a second run changes nothing.

## Not automatic

DynamicFields raises no event when a field version is published, so a run is started by an admin, like the body
migration. The page marks the fields whose stored values are below the newest version.
