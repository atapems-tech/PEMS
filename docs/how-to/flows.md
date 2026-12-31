# Workflows: statuses, moves, votes, persons

For who writes the workflow of a model. It stands in the model file, in `workflows`; there is no file of its own. Inputs: `python tools/definitions/inputs.py flow`, `flow.status`, `flow.transition`, `flow.vote`, `flow.effect`, `flow.timer`. Where each section stands: [chapter 14](../guidelines/14-four-kinds-structure.md).

## 1. The record's own flow, or a flow beside it

- **Own flow** (`model`): the field `status` of the record follows it. A model has one.
- **Beside the record** (`of`): the record keeps its own status, the approval runs next to it and stands where its open task is. Use it for an approval that belongs to one step of a longer life, such as finishing a contract.
- A move of the own flow that must wait for the approval says `beside`: with only `flow` the approval must not run; with `status` it must stand there, so a record without an approval is refused too.
- An action that moves both moves the approval first.
- `rows`: statuses and moves are rows of two models, for boards whose users make their own statuses.

## 2. Statuses

- One `initial`, one or more `final`. A side end (cancelled, rejected) says `aside`: the stepper shows it only for a record that is there.
- `enter` holds what happens whenever a record arrives, by every way.
- A status or move no longer offered is `retired`; records and history still show its title.

## 3. Who may take a move

| Say | When |
|---|---|
| `roles` | everybody with the role |
| `permission` | a right (Module.Action) besides the roles |
| `responsible` of the status | one person has to act: the holder of a responsibility, the manager of the requester, the person in a field |
| `vote` of the status | several persons decide |
| `gate` | who passes a gate of the model; `"by": "gate"` lets them take it in place of the responsible person |
| `authority` | the rows of a rule table decide, for example by amount |
| `"by": "step"` | only a step of an action takes it, nobody is offered it |

**Who may not** (SCRUM-1514):

| The rule | Say it with | What the person sees |
|---|---|---|
| Whoever started the record | `forbidInitiator` | the step is shown and refused with the standard sentence |
| Whoever a field names, or any other state of the record | `condition` | the step is not offered |
| The same, but they should read why, or a role may pass over it | `deny` with `when`, `message`, `override` | the step is refused with the message; a pass over it is logged |

- `skip` of `responsible` names the move that is taken when nobody is responsible.
- `route` checks before the move that every later status has somebody. `otherwise` is the move taken when it does not.
- `facts` are values these conditions read besides the fields of the record.
- `"comment": "required"` asks for a comment.
- A role that sees only its own records and approves others needs `{ "candidate": true }` in the row access of the model, else it cannot open what it has to decide.

## 4. Where persons come from

A model says in `storage.persons` that its rows name responsible persons; no code names a table.

- By `kind`: a responsibility of that kind finds its persons in the rows whose `key` field holds its key. `employee`, `position` or both; `priority`, `from` and `to` when they change over time.
- By `group` and `facts`: only the rows of the record's own region, unit or project count.
- By `scope`: a responsibility with that scope keeps only the persons of the chosen groups.
- One model for each kind and each scope. A kind no model names finds nobody.

## 5. Votes

- `participants`: `roles`, `field` (a person of the record), `each` (the persons of a list) or `given`: the step that enters the status names them in its value `participants`.
- `strategy`: `all`, `any`, `minimum`, `last`.
- `empty`: what happens when there is nobody to vote: `refuse` (default) or `approve`.
- `choices` with `comment` lets a voter answer without deciding.
- `perRole`: a user who holds two of the roles casts one vote for each. `voteAs` of `workflow.transition` says for which one; it narrows to a role the user holds and never gives one.
- `eachVote` runs the effects at every vote, not only at the decision.

## 6. What a move does: `effects`

`set-field`, `create-record`, `update-records`, `clone-record`, `notify`, `resolve-notifications`, `personal-rules`, `post`, and for quantities that are held `allocate`, `consume`, `release`, `settle`.

- A value is an expression over `record`, `posted`, `user`, `step` and, over child rows, `row`. A fixed text is quoted: `"'Closed'"`. `now()` is the time of the move. A day of the record compares with `today()`, a moment (it keeps its time) with `now()`, in conditions and values alike.
- `match` and `where` are the words of a [where](read-rows.md#2-which-rows-the-words-of-where), not expressions.
- `"when": "!isEmpty(posted.x)"` leaves a field alone when nothing was posted.
- A text that is stored stands in fa and en in `texts` of the effect, read as `step.texts.name`: it is written in the language of the person who takes the step.
- All effects and the move are one transaction. Notices go out after it.

## 7. Parts of the record in the stages: gates

Who may change a part of the record in which status is a named gate in `access.gates` of the model. The same gate answers the write, the button and the column of a list, so the rule stands once.

```json
"gates": { "lines": {
  "permission": "Order.Edit", "where": { "status": ["draft", "checked"] },
  "message": { "fa": "...", "en": "The lines are changed until the order is approved." } } }
```

- Child rows name the gate of their parent with `anyOf`: `[ { "on": "order", "gate": "lines" } ]`.
- `refused` is the log row of a refusal; it is written after everything was undone. The log of a change that is allowed is the last step of the action.

## 8. Taking a move in an action

`workflow.start`, `workflow.transition`, `workflow.cancel` with `model`, and `flow` for a flow beside. The move is named by its slug or by its `action` (Approve, Reject, Return, Cancel ...), which also gives the button its colour and question.

- `"idle": "skip"` leaves a record whose flow does not run as it is.
- `"unavailable": "skip"` leaves out a move the user may not take; the task stays open and the message says so.
- `actAs` names for whom the user acts, always from their own discipline or employee.
- Two starts at the same moment: the second is refused.

## 9. Time

- `timers` of the flow take a move for the records their `where` finds. By age: `age` with a setting; without the setting the timer is off.
- `reminders` of the model tell persons: `when`, `to`, `title`, `message`, once at a time (`at`, `stamp`) or daily (`time`).

## 10. Records of an old workflow

`legacy` of the flow says how they go on: old stages to statuses, and how a finished run ended. It runs once for each flow with the install. What cannot be carried over is named in the start log, never dropped in silence. More: [adopt and upgrade](adopt-and-upgrade.md).
