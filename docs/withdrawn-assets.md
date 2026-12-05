# Withdrawn files (MD3)

[العربية](withdrawn-assets.ar.md)

Storage can withdraw a file (a legal order, expired rights, an editorial decision). From then on every address of that
version answers `410 Gone`. Content takes the file out of the posts that are live.

## What happens

On `storage.file-withdrawn.v1`, for every live post that holds the file (`GET /items/{id}/holds`, owner `content`;
only the pinned version when the event names one):

1. **A system correction**: a new published revision, outside the desk pipeline. The post stays published; its working
   version, state, schedule and approval do not change.
2. The file's value becomes a **placeholder**. Its caption, alternative text and credit (and their translations) and its
   pin are dropped:

   ```json
   { "withdrawn": { "reason": "legal", "at": "2026-12-05T10:00:00Z" },
     "mediaId": null, "itemId": "<storage item id>", "width": 1200, "height": 675 }
   ```

   `width` and `height` are there only when known (they keep the layout). There is no address. The legal note is never copied.
3. The revision list and the history record who withdrew it and why (`asset withdrawn`); the revision diff shows the
   value as withdrawn.
4. `content.post-updated.v1` with `change: "asset-withdrawn"`, and the post's cached rendered pages are dropped.
5. After the commit, the post's old holds are released.
6. A **work item** `content:asset-withdrawn:{id}` for the post's owner (in the post's unit), at
   `contents/asset-withdrawals/{id}`.

The event may be delivered again: a post that no longer names the file is left alone.

A takedown of a whole post is still `Unpublish` with the reason `takedown`.

## The work item

| State | Meaning | Closed |
|---|---|---|
| `open` | The live post shows a placeholder. | no |
| `reinstated` | `storage.file-reinstated.v1` arrived: the file may be put back. Nothing is restored by itself. | no |
| `replaced` | The post was published again without the file. | yes |
| `put-back` | The file was put back. | yes |
| `dismissed` | Closed without a change; the placeholder stays. | yes |
| `unpublished` | The post was taken down. | yes |

- **Replace the file**: edit the post and publish it again.
- **Put back** (after a reinstatement, needs `content.publish` on the post): restores the value, its texts and its pin in
  the live version. `409` while Storage still reports a withdrawal.
- **Dismiss** (the post's owner or a publisher).

## API

| Endpoint | Does |
|---|---|
| `GET /asset-withdrawals/{id}` | The work item, with `canPutBack` and `canDismiss`. |
| `POST /asset-withdrawals/{id}/put-back` `{ "version" }` | Put back. |
| `POST /asset-withdrawals/{id}/dismiss` `{ "version" }` | Dismiss. |

## Setup

Content's service client needs `storage.lifecycle` (as for the holds of MD2) and subscribes to the two Storage events.
Without the permission the event is retried and the failure logged.

## Limits

- Posts are found by their holds: a publication from before MD2, or one that went live unpinned, is not found.
- The working version keeps the file id. Publishing it again unchanged would name the withdrawn file; Storage still
  answers `410`, and DynamicFields' publish validation reports a placeholder.
- Addresses typed inside rich text are not rewritten.
- Translations of a corrected post's other values wait for the next publication, as usual.
