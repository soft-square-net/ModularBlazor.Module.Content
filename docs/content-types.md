# Content types

[العربية](content-types.ar.md)

A content type is the kind of a post: a DynamicFields root post field (`post.article`, `post.recipe`, or any root field
a tenant publishes). Its fields are made in Dynamic Fields. Content keeps a few settings per type, on the **Content
types** page (`contents/types`), which also links to the parts other modules hold (fields, workflows, designer
templates, SEO policy). A link shows only while that module's menu entry does.

## Settings

| Setting | Meaning |
|---|---|
| `listPage` | The site lists the type's posts at `/{language}/{urlPrefix}`. Off by default. |
| `names` | The type's name by language (`ar`, `en`, `en-gb`, ...). |
| `urlPrefix` | Copied from the field when the settings are saved. Save again after changing the field's prefix. |
| `pressIds` | The presses that offer the type. Empty: every press. |

Saving needs `content.manage` for the whole tenant. A new post is refused when the press of its category does not offer
its type; posts that exist already stay as they are. A type that is no longer published stays listed on the page, so its
list page can be turned off.

A post's root must be made of its kind: a new post, or an edit, with another root schema id is refused (`legacy.basic`,
a title and a body only, still passes, and a post stored with another schema keeps it).

## API

| Route | Who | What |
|---|---|---|
| `GET /api/content/kinds/settings` | signed in | The stored settings. |
| `PUT /api/content/kinds/{kind}/settings` | `content.manage`, tenant-wide | `{ "listPage", "names", "pressIds" }`, all of them. |
| `GET /api/content/public/kinds` | anonymous | `[{ "key", "urlPrefix", "names" }]` of the types with a list page. |
| `GET /api/content/public/lists/{language}?kind={key}` | anonymous | The published posts of the type, shaped as the other public lists. |
