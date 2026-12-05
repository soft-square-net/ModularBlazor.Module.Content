# Revisions, diff and restore

[العربية](revisions.ar.md)

Every change of a content's values and of a post's root is kept, can be compared with any other, and can be brought back.
History is never rewritten: a restore is a new revision, made through the same rights, pipeline and version checks as an
edit.

## What is versioned

| What | Where | When a revision is taken |
| --- | --- | --- |
| A shared content's values (a paragraph, an image, a gallery with its images) | `content_revisions` (`ContentRevision`) | Every change of its values (create, edit, restore) |
| A post's title, root values (headline, summary, lead image...) and the arrangement of its contents | `post_revisions` (`PostRevision`, kind `working`) | Every change of any of these (create, edit, root edit, attach/detach/reorder, restore); a workflow step alone takes none |
| What readers got from a publication | `post_revisions` (kind `published`, with the content revisions it pinned) | Every publication (now or scheduled) |

A post revision keeps the whole document as it was then (the root and every content's values), so two post revisions
compare as one tree. A post stored before revisions existed has none until its first change, which keeps its state before
that change as revision 1 (`baseline`). Its working and published versions can always be compared.

The Desk's accepted revision (`acceptedRevision`) is what a post publishes; the list marks it, the revision that is current,
and the posts whose live version shows a revision.

## Routes

| Route | Who | What |
| --- | --- | --- |
| `GET /contents/{id}/revisions` | Whoever sees the content | Newest first: who, when, the stage it was in, `accepted`, `current`, `liveIn` (post ids), `pinnedIn`; `canRestore` |
| `GET /contents/{id}/diff?from=&to=` | Whoever sees the content | The structured diff. `from`/`to`: a revision number, `working` (current) or `accepted`. Defaults: accepted (else the previous) → current |
| `POST /contents/{id}/restore` `{version, revision, nodeId?, key?}` | The stage's editors (like an edit) | The revision, one node of it, or one value of that node, as a new revision |
| `GET /posts/{id}/revisions` | Whoever sees the post | Newest first: kind (`working` or `published`), action, who, when, state, title, `live`, `latest`; `canRestore` |
| `GET /posts/{id}/diff?from=&to=` | Whoever sees the post | `from`/`to`: a post revision number, `working` (now, contents at their current revisions) or `published` (live). Defaults: published (else the previous revision) → working |
| `GET /posts/{id}/tree?side=` | Whoever sees the post | One side (a revision number, `working` or `published`; default `working`) as the tree the diff compares: `{ side, root }`, the root and every content with its values and style. For raw JSON views (the diff window's "Raw" tab) |
| `POST /posts/{id}/restore` `{version, revision, nodeId?, key?}` | See below | A post revision as new revisions |

A post restore:

- **whole revision** (no `nodeId`, or `$root` without `key`): the title, root values, the arrangement of the contents, and each
  content's values as they were (a content that differs gets a new revision by its own edit rights). Needs the post's edit
  right (owner while editable, reviewer on shift, Desk; a Desk restore cancels a schedule and needs re-approval, as any Desk
  edit). A content deleted since, or archived and no longer used, stops it with 409.
- **one root value** (`$root` + `key`): a post edit.
- **one node of a content, or one value of it** (`nodeId` of a node the post's contents hold now, `key`): a new revision of
  that content, by the content's edit rights.

Every restore sends the version the caller saw (409 when it changed), respects the content lock, and moves the content as
the pipeline says for an edit (an accepted content goes back to the Desk). The history says where it came from
(`restored`, "revision 7 from revision 3", "from post 12 revision 4").

## The diff (`RevisionDiff`)

The diff matches nodes by their node id. It is the contract ContentDesigner's diff window (R3) renders; the Monaco "Raw"
tab there shows the same two sides as JSON.

```jsonc
{
  "subject": "post",                 // or "content"
  "subjectId": "42",
  "from": { "revision": 3, "label": "revision", "by": "u1", "at": "...", "state": "Draft", "schemaId": "post.news", "schemaVersion": 2 },
  "to":   { "revision": null, "label": "working", ... },   // label: revision | working | published | accepted
  "identical": false,
  "summary": { "changed": 2, "added": 1, "removed": 0, "moved": 1, "styleChanged": 1 },
  "fieldsKnown": true,               // false: DynamicFields did not answer; labels are the keys
  "nodes": [                         // every node of either side in reading order; a removed one where it was
    {
      "nodeId": "$root", "change": "changed", "moved": false,   // change: unchanged | changed | added | removed
      "fieldKey": "post.news", "fieldVersion": 2, "fromFieldVersion": null,
      "fieldTitle": "News", "title": "Floods in the north",
      "parentId": null, "fromParentId": null, "depth": 0,
      "contentId": null,             // in a post: the content holding the node (where its restore goes)
      "values": [
        { "key": "headline", "label": "Headline", "kind": "Text", "change": "changed",
          "before": "Floods in the north", "after": "Floods in the south",
          "texts": [ { "language": null, "formatOnly": false,
                       "words": [ { "op": "equal", "text": "Floods in the " }, { "op": "delete", "text": "north" }, { "op": "insert", "text": "south" } ] } ],
          "assets": null },
        { "key": "image", "label": "Lead image", "kind": "Asset", "change": "changed", "before": "f1", "after": { "id": "f2", "fileVersion": 3 },
          "texts": null,
          "assets": [ { "before": { "fileId": "f1", "fileVersion": null, "caption": "Old", "alt": null, "credit": "AFP" },
                        "after":  { "fileId": "f2", "fileVersion": 3, "caption": "New", "alt": null, "credit": "AFP" } } ] }
      ],
      "style": [ { "path": "desktop.span", "change": "changed", "before": 6, "after": 12 } ]
    }
  ]
}
```

- **Text and rich text**: word-level runs (`equal`, `insert`, `delete`; whitespace kept, so the runs give back either side).
  A word is a run of letters, marks and digits of any script: Arabic keeps its diacritics in the word. Rich text is compared
  by what readers read (tags out); a change of markup alone is `formatOnly`. A value kept per language is compared per
  language (`language`).
- **Assets**: the Storage file id, the file version a value pins (null: the current one; pinning at publication comes with
  Media's MD2) and the caption, alternative text and credit, from the value itself or from the node's `caption`/`alt`/`credit`.
- **Moved**: under another parent (`fromParentId`), or out of the longest run of siblings that kept their order.
- **Style** is listed apart, by dotted path.
- Labels, kinds and field titles come from DynamicFields' published field versions.

## The post page

"Revisions and changes" on the post page (Contents Management) lists the revisions, compares any two sides (now, published,
a revision), shows each changed value with its label, struck-out and underlined words, images by file, version and caption,
and style changes folded apart, and restores a value, a part, or the whole older revision (with a confirmation).

When ContentDesigner is in the user's catalog, "Open in the diff window" opens its revision diff window (R3,
`Module.ContentDesigner/revision-diff`) on the two sides chosen here: a movable, non-modal window with the post's content
and its design side by side, Monaco's diff of the JSON as a "Raw" tab, and restore of the content, the design or both. When
the window closes after a content restore, the page reads the post again.
