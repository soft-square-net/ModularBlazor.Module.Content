# Pinned files of a published post (MD2)

Arabic: [pinned-files.ar.md](pinned-files.ar.md).

A published post keeps showing the files it went live with, and their caption, alt and credit, until it is republished or
taken down. A new file version, a new crop or a changed text in Media changes nothing on the live page.

## What a publication pins

Every publish path (Desk's publish, a schedule the clock or `publish-due` publishes, a workflow's publish) builds the
live document through `PostContents` (`PlanAsync`, `DueDocumentAsync`), which asks `AssetPinning` to write, into each
node's content, the files it shows:

```json
"$assets": { "0193…": { "fileVersion": 3, "texts": { "ar": { "alt": "…" }, "en": { "alt": "…", "caption": "…", "credit": "…" } } } }
```

- the file's **current version** in Storage (`GET api/storage/items/{id}`);
- **Media's texts** in every language (`POST api/media/files`): alt, caption, credit.

The file values stay file ids, and the working document never carries pins (a revision restored into the draft drops
them). A **republish re-resolves**: it pins the versions and texts of that moment.

## Media's texts or the post's own

A caption, alt or credit the post fills **overrides** Media's; an empty one **shows Media's**, in the page's language (a
culture falls back to its language only, never to another one). Which values are a file's texts is DynamicFields' rule
(`{key}Alt` / `alt`, `caption`, `credit`; see DynamicFields' `docs/asset-texts.md`). Values written before MD2 are
overrides: nothing was migrated, those posts look the same.

**A required alt is satisfied by either side.** Desk's publish (and a schedule) is refused when the post leaves a required
alt empty and Media has no alt for the file in the post's language. When Media cannot be asked, nothing is refused. The
clock never refuses (it was checked when the post was scheduled).

Required means required for that content: marked so on the field, or asked for by the value's "required when" rule. A
DynamicFields image field with an optional image uses the rule "when the image is set", so a post without the image needs
no alternative text.

## Holds

After each change of what readers get (`PostLiveChanged`), `PostAssetHolds` makes Storage's holds of
`owner=content, reference=post:{id}` exactly the pinned versions (`PUT api/storage/holds/sync`). An unpublish or takedown
releases them all. Storage serves a held version at its version address (`/api/storage/public/{tenant}/{id}/v{n}/…`) and
keeps its renditions. The page asks Storage for the pinned versions (`?fileVersion=n`); a version no longer held answers
with the current one.

Best effort: a failure is logged and never fails the change. Without the holds the page still renders, from the file's
current version.

## Setup

Content's service client (`Content:Render:ServiceAuthority`, `ServiceClientId`, `ServiceClientSecret`) is used for these
calls: give it **`storage.lifecycle`** (holds) in every tenant, and `media.access` to read Media's texts. Without a service
client, the caller's token is used.

## Diff

A diff between two publications shows a file pinned at another version as a change of that file value (its version
before and after). Against the working copy (which pins nothing) the same file is not a change. The pins are never a
value of their own in a diff.

## Limits

- The **focal point** is the file's, not the version's: moving it re-crops a pinned version's renditions too (Storage
  redirects the old rendition address). The image bytes do not change.
- Content Designer and Readers render with their own code: they show the post's own texts and the current versions until
  they read `$assets` too.
