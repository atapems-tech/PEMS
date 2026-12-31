#!/usr/bin/env python3
"""Wide classes of faults over all shipped definitions, one function for each (faults_opened.py, faults_shown.py, faults_saved.py). A repaired class cannot come back: a hit
without a reason in ACCEPTED answers 1, and so does a reason nothing needs any more.

    python tools/definitions/faults.py                  # the count of each class, then the hits
    python tools/definitions/faults.py --check
    python tools/definitions/faults.py --class 3 --accepted

A hit is told as `<file> <address in the definition>: <what>`. Held by others and not looked for here: colours on pages (BadgeTonesShippedTests), labels of
choice columns (ChoiceTitlesTests), `{name}` in addresses (RowAddressesTests), rights of buttons (OfferedButtonsTests), sources and actions nobody names
(LostLinksShippedTests), form fields no step reads (tools/unify/lost_parts.py). Standard library only."""
from __future__ import annotations

import argparse
import sys
from collections import Counter

import faults_opened as opened
import faults_saved as saved
import faults_shown as shown
from shipped import Shipped

CLASSES = {
    1: ("a button where its action refuses", opened.offered_where_refused),
    2: ("a form that hides what is stored", opened.edits_without_load),
    3: ("the number of a record for its name", shown.numbers_of_records),
    4: ("a word without texts", shown.words_without_texts),
    5: ("a link and its target do not agree", opened.unread_parameters),
    6: ("a posted value nobody sends", opened.values_nobody_sends),
    7: ("a text box for another kind of value", shown.texts_for_values),
    8: ("a word that is no choice of its field", shown.words_no_choice_has),
    9: ("a name the rows do not have", shown.names_no_source_gives),
    10: ("late a day early", shown.late_a_day_early),
    11: ("a number of the settings in a text", shown.numbers_of_settings),
    12: ("nothing leads to it", opened.nobody_reaches),
    13: ("two limits for one thing", shown.limits_that_differ),
    14: ("rows of the customer without a place", shown.rows_without_a_place),
    15: ("a select nobody fills", shown.choices_nobody_fills),
    16: ("a unit said in one language", shown.units_in_one_language),
    17: ("one of few words asked as a text", shown.sets_typed),
    18: ("a search that finds nothing", shown.searches_nothing),
    19: ("what nobody knows by heart to be typed", shown.typed_by_heart),
    20: ("a form that empties what is stored", opened.empties_what_is_stored),
    21: ("a list that is not told whose it is", opened.lists_not_told),
    22: ("a range that may end before it begins", saved.ranges_unguarded),
    23: ("an amount below zero", saved.amounts_unguarded),
    24: ("a record under itself", saved.parents_in_a_circle),
    25: ("filled in and never shown", saved.filled_never_shown),
    26: ("shown and never filled in", saved.shown_never_filled),
    27: ("a sentence in one language", saved.sentences_in_one_language),
    28: ("an inner number in a text", saved.inner_numbers_in_texts),
    29: ("a stored word in a message", saved.stored_words_in_messages),
    30: ("a name nothing has in a text", saved.names_of_nothing),
}

# (class, the reason): the address of each accepted hit, without its file when no other file has it. The reason counts for these places only.
ACCEPTED = {
    (1, "a test is judged in the same save that records it, so no test stays in this state"): ["components/permit-gas-tests"],
    (2, "the reason or note of this step, written once with it"): [
        "forms/letter-complete-referral", "forms/letter-sign", "forms/eng-doc-freeze", "forms/eng-doc-unfreeze", "forms/transmittal-acknowledge",
        "forms/transmittal-cancel", "forms/transmittal-record-response", "forms/production-batch-block", "forms/production-batch-reject",
        "forms/production-order-hold", "forms/production-order-cancel", "forms/production-run-hold", "forms/production-run-cancel",
        "forms/reliability-rcm-recommendation-accept", "forms/reliability-rcm-recommendation-reject"],
    (2, "the first text or number of this step, which runs once"): [
        "forms/mdb-hard-copy-shipped", "forms/moc-assess-risk", "forms/moc-record-implementation", "forms/po-add-lines",
        "forms/production-run-close-stop"],
    (2, "the answer of the other side, given once"): [
        "forms/eng-doc-comment-reply", "forms/vdr-comment-reply", "forms/eng-intel-comment-response"],
    (2, "one value is chosen anew, the page beside it shows the old one"): [
        "forms/eng-doc-comment-action", "forms/vdr-comment-action", "forms/eng-intel-comment-action", "forms/procurement-package-communication-status",
        "forms/procurement-package-advance", "forms/work-order-set-supply-code", "forms/work-order-legacy-assign", "forms/team-position-move"],
    (3, "the number of the installation is its name"): ["pages/license args/installId"],
    (3, "a log names its own entry, and records of every kind, by number"): [
        "pages/audit-log args/auditLogId", "pages/authorization-audit args/authorizationAuditLogId",
        "pages/users-details regions/content/audit/inputs/resourceId"],
    (3, "a record of any kind may be meant, so no one list can offer it"): [
        "pages/users-details regions/content/simulator-filters/inputs/resourceId", "pages/authorization-simulate regions/content/list/inputs/resourceId",
        "pages/authorization-simulate regions/content/filters/inputs/resourceId", "forms/barcode-generate targetId"],
    (4, "the name and version of a method, the same in every language"): [
        "pages/criticality-assessment-dashboard regions/content/counts/inputs/frameworkVersion",
        "pages/reliability-ram regions/content/weibull/inputs/methodologyVersion"],
    (7, "the editor of the definitions shows the words a definition stores"): [
        "forms/designer-set-scalar", "forms/designer-workflow-transition"],
    (12, "only the vendor's own installation signs a package, every other one refuses; docs/deployment/SCRUM-767-rehearsal names the addresses"): [
        "forms/packager-definitions", "forms/packager-feed", "forms/packager-feed-preview", "forms/packager-install", "forms/packager-update"],
    (14, "links between two lists, chosen in the form of a failure mode or a failure cause"): [
        "seed/maintenance-cause-mechanisms", "seed/maintenance-mode-causes"],
    (14, "no right exists yet for who may keep these rows: a question to the owner"): [
        "seed/permits-execution-requirement", "seed/permits-gas-limit", "seed/permits-gas-validity", "seed/permits-simops-rule"],
    (14, "the steps of a process that is fixed; the rows only give each step its name and who may be added to it"): ["seed/part-catalogue-reference-data"],
    (17, "read documents and imports store words of their own here; the choices only give the usual ones a title"): [
        "forms/eng-doc-issue issuePurpose", "forms/intake-route issuePurpose", "forms/eng-doc-edit documentType"],
    (19, "a record of any kind may be meant, so no one list can offer it"): ["forms/barcode-generate targetId"],
    (19, "only the vendor's own installation signs a package, every other one refuses"): [
        "forms/packager-definitions", "forms/packager-feed", "forms/packager-feed-preview", "forms/packager-install", "forms/packager-update"],
    (19, "a new name that is made up here, or handed over by the vendor"): [
        "forms/definition-create key", "forms/tm-create-space key", "forms/designer-module-create license", "forms/designer-module-settings license"],
    (19, "the editor of the definitions hands it over, and any definition may be meant"): ["forms/designer-set-value ref"],
    (19, "free words of a help text or an import file, no record stands behind them"): [
        "forms/help-article helpKey", "forms/help-visual relatedHelpKey", "forms/help-visual manualDefinitionText", "forms/disciplines importAliases"],
    (19, "the names of the roles are not shown to everyone who writes a help text"): ["forms/help-article relevantRoles"],
    (19, "still to do: the list depends on the kind chosen in the same form, and no source can follow it yet"): [
        "forms/definition-grant-create definitionKey", "forms/pc-admin-save-responsibility scopeValue"],
    (22, "the level of a risk goes down by the action, so the later one is the lower"): ["fields/to-level"],
    (24, "the letter is new when it is registered, so nothing stands under it yet"): ["fields/parent-letter"],
    (24, "the same risk in the register of another unit; nothing walks from one to the next"): ["fields/same-as"],
    (25, "each name may be shown only to who may see that record: a question to the owner"): [
        "forms/dcc-register-incoming linked-documents", "forms/dcc-register-incoming linked-requisitions",
        "forms/dcc-register-incoming linked-transmittals", "forms/dcc-register-incoming linked-vdr-items"],
    (25, "no page lists the parties of letters yet: a question to the owner"): ["forms/dcc-register-incoming party-type"],
    (26, "no form sets the limits of a stock yet, and who may is a question to the owner"): [
        "components/material-item-stocks instances/table/inputs/minimum", "components/material-item-stocks instances/table/inputs/maximum"],
    (27, "read by the AI engine, not by a person"): [
        *(f"actions/chat-ask parameters/steps/focused/parameters/values/{n}" for n in ("data", "documentsTitle", "equipmentTitle", "ordersTitle",
            "quotationsTitle", "requisitionsTitle", "vendorDocumentsTitle", "workOrdersTitle")),
        "actions/chat-ask parameters/steps/general/parameters/values/data", "actions/reliability-ai-insights-generate parameters/steps/c/parameters/values/facts",
        "actions/reliability-ai-insights-generate parameters/steps/made/parameters/values/model-name"],
    (27, "the marks of the long text of a part, read again by the same action"): [
        "actions/pc-request-edit parameters/steps/w/parameters/values/code", "actions/pc-request-edit parameters/steps/w/parameters/values/vendor",
        "actions/pc-request-load-part parameters/steps/w/parameters/values/line"],
    (27, "the printed form of a part request is an English sheet"): ["sources/pc-request-print parameters/stages/6/compute/determinedLine"],
    (27, "the name and version of a method, the same in every language"): ["sources/rel-weibull parameters/stages/2/compute/methodologyVersion"],
    (27, "the stored word of a state, its title stands beside it or in the flow"): [
        "sources/home-status-names parameters/rows/9/columns/status", "actions/work-order-reopen parameters/steps/target/parameters/values/to"],
    (28, "read by the AI engine, not by a person"): ["actions/chat-ask parameters/steps/near/parameters/texts/lines/row"],
    (30, "the name of a method or a technical word, no name of a page"): [
        "rules/validation/0/message", "pages/rcm-fmea/payload/regions/content/intro/inputs/blocks/0/text"],
    (30, "a part of a form in the editor, named by the catalog of the definitions"): [
        "pages/definition-studio/payload/regions/content/form-lines/inputs/empty"],
}


def reason(number: int, at: str) -> str | None:
    """Why a hit is accepted; `at` is its file and address."""
    address = at.partition(" ")[2]
    return next((why for (of, why), places in ACCEPTED.items() if of == number and any(address == p or address.startswith(p + " ") for p in places)), None)


def hits(shipped: Shipped, numbers=CLASSES) -> dict[int, list[tuple[str, str]]]:
    return {n: list(dict.fromkeys(CLASSES[n][1](shipped))) for n in numbers}


def unused(found: dict[int, list[tuple[str, str]]]) -> list[str]:
    """The accepted places no hit stands at any more."""
    there = {n: [at.partition(" ")[2] for at, _ in of] for n, of in found.items()}
    return [f"{n}: {p}" for (n, _), places in ACCEPTED.items() if n in there for p in places
        if not any(a == p or a.startswith(p + " ") for a in there[n])]


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--check", action="store_true", help="answer 1 when a hit has no reason or a reason has no hit")
    parser.add_argument("--class", dest="number", type=int, choices=CLASSES, action="append", help="only this class")
    parser.add_argument("--accepted", action="store_true", help="tell the accepted hits too")
    args = parser.parse_args(argv)
    found, left = hits(Shipped(), args.number or CLASSES), Counter()
    lines = []
    for n, of in found.items():
        for at, what in of:
            why = reason(n, at)
            left[n] += why is None
            if why is None or args.accepted:
                lines.append(f"{n} {at}: {what}" + (f" (accepted: {why})" if why else ""))
    for n, of in found.items():
        print(f"{n:2} {left[n]:4}  {CLASSES[n][0]}" + (f" ({len(of) - left[n]} accepted)" if len(of) > left[n] else ""))
    gone = unused(found)
    print("", *lines, *(f"accepted, but not found any more: {g}" for g in gone), f"\n{sum(left.values())} faults", sep="\n")
    return int(args.check and bool(sum(left.values()) or gone))


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
