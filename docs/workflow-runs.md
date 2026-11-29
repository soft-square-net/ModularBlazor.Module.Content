# Posts of workflow runs

[العربية](workflow-runs.ar.md)

The workflow engine (Elsa) decides the process; Content keeps the record. While its run is live, a post a run is bound to
changes its state only through the run's commands, and its contents are locked while someone works on them. All of it sits behind a per-tenant
switch that is **off** until the workflows that send the commands are installed.

## The switch

| Route | Who |
| --- | --- |
| `GET /workflow-settings` | any content permission that works on posts |
| `PUT /workflow-settings { "commandsOnly": true }` | a tenant admin (`access.grants.manage`) |

While it is off every post keeps the manual rules, commands get 409 and there are no locks. Turning it off releases every
lock and gives the posts of runs back to the manual rules.

## The run of a post

`bind-run` stores the run's id on the post, once. Only the draft of the NewsRoom project the run was started for can be
bound (Content knows the project from NewsRoom's events, so the command is refused with 409 until the event has arrived),
and only while that project is open and the post was never published. A run belongs to one post.

## Commands

`POST /posts/{id}/workflow/commands`, from the engine's service client only (`Content:Workflow:ServiceSubject`,
`elsa-workflows` by default), which also needs `content.unit.assign` on the post (and on the content a command names).
The engine needs `dynamicfields.read` too: kinds and values are checked with the caller's token.

| Field | |
| --- | --- |
| `commandId` | the engine's id; sending the same command again changes nothing (`replayed`), another command under it gets 409 |
| `runId`, `pressId` | must be the post's (403) |
| `expectedVersion` | the post's version, or the content's when `contentId` is given (409) |
| `contentId` | `assign` and `file-in-unit` only; the content must be one the post uses, of its press (403) |
| `decision { userId, taskId }` | the person whose decision this is. The engine takes it from the answered task, never from a workflow's inputs. Content checks **that person's** right as if they took the step; the engine's own rights never stand in |

| `type` | Decision | The decider needs |
| --- | --- | --- |
| `bind-run` (`projectId`) | none | |
| `set-state` `submitted` | required | to be the owner |
| `set-state` `accepted` | required | `content.accept` |
| `set-state` `approved` | required | to be the assigned reviewer, with `content.review` |
| `set-state` `returned` (`reason`) | required | what returning by hand needs |
| `mark-processed` | optional: the owner's only | refused while a required content has not been handed in (see [Handing a post in](#handing-a-post-in)) |
| `assign` (`assigneeId`; for a content also `dueAt`) | optional (see [Assigning a reviewer](#assigning-a-reviewer)) | `content.assign`; also `content.transfer` to replace or remove the reviewer of a post in review. A reviewer must hold `content.review` |
| `file-in-unit` (`unitId`; for a content also `dueAt`) | none | |
| `schedule` (`publishAt`) | required | what publishing by hand needs |
| `publish` | optional | what publishing by hand needs; without a decision only a post whose scheduled time has come |
| `unschedule`, `unpublish` | required | `content.publish` |
| `release-locks` | none | |

Once the run is over the run may only `unschedule`, `unpublish` and `release-locks`.

## Handing a post in

`mark-processed` takes the post from its owner, and a processed post may then be given a reviewer without anyone's
decision. So it never takes a post from an owner who may still edit it unless the owner said so:

| The post is | With the owner's decision | Without a decision |
| --- | --- | --- |
| `Draft`, `Returned` | allowed | refused (409) |
| `Submitted`, the owner may still edit it | allowed | refused (409) |
| `Submitted`, the owner's edit window has closed | allowed | allowed |

Another person's decision is refused (403), whatever rights they hold.

## Assigning a reviewer

For the post (no `contentId`), `assign` is no looser than assigning and handing over by hand. An empty `assigneeId`
removes the reviewer and puts the review back in the queue.

| The post is | With a person's decision | Without one |
| --- | --- | --- |
| `Draft` | refused (409): the owner submits it first (`set-state` `submitted`) | refused |
| `Submitted`, the owner may still edit it | `content.assign` | refused (409): it would take the post from its owner |
| `Submitted`, the owner's edit window has closed (`Content:OwnerEditWindow`) | `content.assign` | allowed |
| `Accepted`, `Processed` | `content.assign` | allowed |
| `InReview`, another reviewer | `content.assign` **and** `content.transfer` | refused (409) |
| `InReview`, removing the reviewer | `content.assign` **and** `content.transfer` | refused (409) |
| any other state | refused (409) | refused (409) |

There is nothing to remove outside `InReview` (409). By hand, removing a reviewer needs only `content.transfer`; a run's
decision also needs `content.assign`.

## When the run is over

A run is over once Content hears that its NewsRoom project was **killed** or **finished** (published). From then on:

- the post follows the manual rules and rights again, like any post: nothing in the table below is refused, and nobody
  gets a right they would not have on a post without a run. A published post can be corrected and published again.
- the run may only `unschedule`, `unpublish` and `release-locks`; every other command gets 409. Send what the run still
  has to do before its project finishes.
- its locks end, and it takes no new ones.
- a schedule **a killed run made** is not published on its own, neither by the clock nor by `publish-due`. The post stays
  `Scheduled` until a person schedules it again, publishes it or takes it off the schedule (or the run does, with
  `unschedule`). The pages do not mark such a schedule as held. A schedule made by hand, and one of a run that finished,
  still falls due.

Content learns this only from NewsRoom's events. A run that faults or is cancelled while its project stays open is
**not** detected: its post stays with the run until the project is killed or finished, or the switch is turned off.

## What stops being manual

While the switch is on and the run is live, its post refuses these with 409 (after the usual rights checks):

| Refused by hand | Goes through |
| --- | --- |
| submit, accept, assign, approve, return, transfer | `set-state`, `assign` |
| schedule, unschedule, publish | `schedule`, `unschedule`, `publish` |
| changing the post's unit | `file-in-unit` |
| `POST /posts/publish-due` and the clock's due publishing | skip the post; the workflow publishes it with `publish` |
| the clock's review handover | skips the post; the workflow reassigns with a person's decision |

The engine's client can no longer change a run's contents through `PUT /contents/{id}/unit` and
`POST /contents/{id}/assign`: it sends commands. People keep those routes.

Unchanged: taking a published post down (`unpublish`) for whoever may today, editing values, categories, slugs and
translations, and the content pipeline's actions (the locks guard them). Posts without a run keep every rule as before.

A post whose editing is finished and which waits for the next step is `Processed`.

## Content locks

A lock keeps the holder, the run, since when and until when. It ends after 30 minutes without activity
(`Content:Locks:Timeout`).

| Route | Who |
| --- | --- |
| `POST /contents/{id}/lock { postId? }` | whoever may edit the content in its stage, when they start working (viewing takes nothing). `applies: false` when no live run uses the content |
| `POST /contents/{id}/lock/refresh` | the holder |
| `DELETE /contents/{id}/lock` | the holder |
| `POST /contents/{id}/lock/force { reason }` | the unit's manager (`org.units.manage` on the unit or one above) or a tenant admin; the reason is kept in the history |

While it holds, edits, pipeline actions, assignment, deadline and unit changes by anyone else are refused with
"This content is locked by X until T." (workflows included), checked in the same save: of two racing requests one gets 409.
A lock also ends when the holder hands the content in, checks out or their shift ends (that shift's unit and below), the
content is archived, the run releases it, the project is killed or published, or the switch is turned off. Each change is
in the content's history, the feed (`content.lock-changed`) and the integration event
`content.content-lock-changed.v1`.

## Processing times and deadlines

How long a task gets: the section's own time on the press, else the press's, else `Content:Processing:Default` (24 hours).
A section is an Organization unit.

| Route | Who |
| --- | --- |
| `GET /presses/{pressId}/processing-times`, `GET /processing-times/resolve?pressId=&unitId=` | as `GET /workflow-settings` |
| `PUT /presses/{pressId}/processing-time { minutes }` | `content.manage` on the press |
| `PUT /presses/{pressId}/sections/{unitId}/processing-time { minutes }` | the unit's manager |

The workflow turns the time into a deadline and sends it as `dueAt`; the content's work-item events carry it (`dueAt`).

## Run records

`GET /api/content/run-records/post/{id}/runs/{runId}` is the platform's check before it shows something of a run: 204 only
when the caller may see the post as Content's own pages decide it and the post's stored run is that one, otherwise 404 for
both reasons.
