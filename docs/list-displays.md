# Public lists: views and single posts

[العربية](list-displays.ar.md)

`GET /api/content/public/lists/{language}` (and `/terms/{term}`, `/concepts/{concept}`) lists published posts, each
with its HTML in a list display when `?display=card|teaser|list-item` (or a tenant's own) is given.

| Query | Meaning |
| --- | --- |
| `device` | `mobile`, `tablet`, `desktop` or `amp`: the display's tree for that view. Empty: the default tree. A view without its own tree uses the nearest one (AMP → Mobile → Default) |
| `post` | A post's public id: the list is that one post, when it is live in the language, else empty. Not with a term or concept |
| `heading` | The level of each item's title, 2 to 6 |

The answer names the `device` and says in `amp` whether the HTML is AMP markup (`amp-img`). With the tenant's AMP off,
`device=amp` renders the Mobile tree as normal HTML and `amp` is false.

- Items are the published versions: pinned files and their texts, and a sized placeholder for a withdrawn file
  ([withdrawn-assets.md](withdrawn-assets.md)). A withdrawn main image gives no `leadImage`.
- Each item's HTML is cached by display, heading level, device, AMP, language and the post's published version.
- An AMP host adds the CSS for the withdrawn box (`WithdrawnAsset.AmpCss` of DynamicFields.Rendering) to its page.
- Content's own display render of a post leaves out `block.posts` blocks; Content Designer's pages show them.
