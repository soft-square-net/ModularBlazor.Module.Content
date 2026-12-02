# Posts of shared contents

Phase 1 of the Content Designer plan (`Module.ContentDesigner/docs/design-plan.md`, sections 2 and 8): a post is a document
with a URL, composed of shared contents that sections work on and the Desk reviews.

## Model

| Aggregate | Holds |
|---|---|
| **Post** (`articles`) | Kind (`SchemaId`/`SchemaVersion`: a DynamicFields root field), root values, slugs per culture (`post_slugs`), the ordered references to contents (`post_contents`: order, required, pinned revision), the post workflow, translations, the published snapshot |
| **ContentItem** (`contents`) | One paragraph/image/video/...: node id, field key and version, values, section, assignee, stage key, accepted revision, review note; `content_revisions` (version history) and `content_history` (audit) |
| **Pipeline** (`pipelines`) | The tenant's pipeline definition (stages, actions, who), published by Elsa; the built-in default applies until then |
| **FeedEntry** (`events`) | The outbox of the change feed |

- `ContentItem.Revision` counts its values; `ContentItem.Version` counts every change and is the optimistic token callers send back.
- `Post.DocumentJson` is the **working** document: root values plus each content's current revision, in order. It is refreshed in the same save whenever a content changes (`RecomposePostsOnContentChange`), so today's editor, the detail API and translations work as before.
- `Post.PublishedDocumentJson` is assembled at publication from the **pinned** revisions. The public API (`/public/{publicId}`) is unchanged.

## The pipeline

Stages and actions are data (`GET /pipeline`, `PUT /pipeline` with `content.pipeline`). A user action is
`POST /contents/{id}/act { action, version, note? }`: Content checks the stage it starts from, who may take it (`assignee`,
`creator`, or a permission on the content's press/category) and the note it needs, without calling Elsa. Assigning a
content (`POST /contents/{id}/assign`) is not a pipeline action; who may do it is in the README's "Who assigns work".

The default (wave 4 C3: the stage keys are the work-item states, see the README's "Work items, checks and events"):

| Stage | Kind | Edited by |
|---|---|---|
| `assigned` | work | the assignee (the creator while none); the first edit moves it to `in-progress` |
| `in-progress` | work | the assignee |
| `submitted` | review | Desk (`content.publish`): "edit as Desk" |
| `in-review` | review | Desk |
| `accepted` | accepted | Desk; an edit sends it back to `in-review`, the accepted revision stays pinned |
| `returned` | work | the assignee; the first edit moves it to `in-progress` |

| Action | From → to | Who |
|---|---|---|
| `start` | assigned, returned → in-progress | assignee |
| `submit` | assigned, in-progress, returned → submitted | assignee |
| `review` | submitted → in-review | `content.publish` |
| `accept` | submitted, in-review → accepted (pins the revision) | `content.publish` |
| `return` | submitted, in-review, accepted → returned (note required) | `content.publish`, `content.return` |
| `reopen` | accepted → in-review | `content.publish` |

Before C3 the stages were `draft`, `desk`, `accepted` and `rejected`, and `return` was `reject`. The migration
`WorkItemStages` renamed them (draft → assigned, desk → submitted, rejected → returned); `PUT /pipeline` still accepts
the old keys and renames them, and `act` still takes `reject`.

## Invariants

- A post is scheduled or published only when every **required** content has an accepted revision; optional ones without
  one are left out. Schedule and publish pin the accepted revisions; a due publication uses the pins taken when it was
  scheduled.
- A content used by any post cannot be deleted (`409`); archive it instead (posts that use it keep it, no new post can).
- A post uses a content once, and its contents' node ids are unique within it (they key the translations).

## The existing workflow

The post states and rights checks are unchanged. What the post steps now do to contents:

- `PUT /posts/{id}` with a whole document: the root goes to the post; children are matched to its contents by node id.
  A changed one gets a new revision (only a content made for this post; a shared one is edited in the library), a new one
  becomes a content, a missing one is detached (it stays in the library).
- **Approve** (reviewer): the post's own contents still in a work stage are submitted to the Desk.
- **Publish / Schedule** (Desk): the post's contents waiting in a review stage are accepted by that Desk user first, then
  the invariant is checked. The one-click flow still works; a **rejected** required content now blocks publication.

## Change feed

`GET /events?after=&take=` (`content.events` tenant-wide, for Elsa) and `GET /posts/{id}/events?after=` (anyone who sees the
post: its own events and those of the contents it uses, for the studio's hot reload). Same page shape and hold-back
(`Content:EventDelay`, 2 s) as Storage's feed. Types: `content.created`, `content.changed`, `content.state-changed`,
`content.assigned`, `content.archived`, `content.deleted`, `content.attached`, `content.detached`, `post.changed`,
`post.state-changed`. A brand-new post raises none until it is saved (its contents' `content.created` events carry it).

## Migration

`SharedContents` (all four engines) adds the tables and `articles.ContentsSplit` (false for existing rows). The data step
is `ContentBackfill`, a tenant initializer that runs after the schema migrations, behind the tenant database's advisory
lock: each unsplit post's top-level children become contents (revision 1, same node id). Scheduled and published posts'
contents are accepted and pinned; approved and awaiting-re-approval ones wait at the Desk; the rest start in the start stage (`assigned`).
Published snapshots are untouched. It writes no feed events.

## The body tree

SEO phase 2 (Module.Seo `docs/rollout.md`, wave 6a): a post holds **one body** (`block.body`) with its blocks and sections
(`block.section`), plus its lead and related fields.

- Every node of the tree is a content of the post. A `post_contents` row says which body or section it sits in
  (`ParentId`; null at the top) or that it is in the post's **tray** (`InTray`). `Order` stays the reading order over the
  whole tree, a parent before what it holds, the tray last.
- A container's own content holds only its own values. The documents (working and published) are assembled as a tree; the
  tray is left out of both and is never required to publish.
- `PUT /posts/{id}/contents/order` takes the whole shape (`parent`, `inTray` per content). Attaching or creating a content
  takes a `parent` (and an `index` among what it holds) or `inTray`. Detaching a section puts what it held in its place.
- A whole-document edit splits bodies and sections too: each node they hold becomes a content sitting in them. The tray
  stays as it was.
- A container is `block.body`, `block.section`, or a tenant's copy keyed under them (`block.body.long`, `block.section-faq`).

The post page shows the **body outline**: sections fold, contents move up and down, into the section above and out of
their section, and go to the tray and back. "New content" asks where the content goes and offers only the fields that place
allows (the body's or section's child rules; at the top, the kind's).

### The body migration

`POST /body-migration?dryRun=true|false` (content.manage, tenant-wide) wraps each post's top contents in a new
`block.body` made for the post. The old plain body text (`Post.Body`, never part of the document) becomes the body's first
paragraph (`block.paragraph`, value `text`), and its translations move with it. Readers get the same text, now rendered
and checked like any other value.

- The new contents follow the post's state, as the split of shared contents did. A scheduled or published post gets them
  accepted and pinned to revision 1, and its published document and pins are wrapped the same way.
- It leaves out legacy posts (no kind), posts not split yet, and posts that already have a body at their top. Running it
  again changes nothing.
- One `post_body_backups` row per wrapped post keeps what it was. `POST /body-migration/revert` puts back every post nobody
  changed since (same version) and removes the contents it made unless another post uses them. A reverted post is not
  wrapped again.
- It is an admin step, not a startup step: run it once the tenant's post kinds allow `block.body`.

## Not yet

- Translations stay per post (overlays on the working document); per-content translations come with the designer.
- Slugs are stored and edited (`PUT /posts/{id}/slugs`); no default slug is generated and there is no public lookup by
  slug yet (phase 8).
- `SectionId` is legacy: a content of a unit has the `section:{unit id}` scope (the department rota's grant), and
  `shifts.section-moved.v1` remaps sections to units (see the README's "Categories and units"). The column goes with S4.
- Feed retention (`events` grows); a sweep like Storage's comes with the Elsa phase.
