"""Drafts of semantic-review and waiver records. A draft is never an approval (AGENTS.md, ADR-007).

`aak validate --write-review-template` and the `aak studio` bridge both build review templates here. Waiver drafts cite a
decision placeholder that does not resolve, so a draft pasted unchanged fails WVR001 instead of waiving anything.
"""

from __future__ import annotations

from typing import Any, Iterable

NON_WAIVABLE = frozenset({"WVR001", "REV001"})
WAIVER_DECISION_PLACEHOLDER = "architecture/decisions/REPLACE-WITH-ACCEPTED-DECISION.md"


def review_template(results: Iterable[dict[str, Any]], authority_document: dict[str, Any], revision: str) -> list[dict[str, Any]]:
    """One review record per pending finding that carries a fingerprint, with every judgment left to the authority."""
    authority_mode = authority_document["enforcement"].get("mode", "team")
    if authority_mode == "solo-maintainer" and len(authority_document["authorities"]) == 1:
        template_authority = authority_document["authorities"][0]
        authority_id = template_authority["id"]
        reviewers = template_authority["principals"]
        approval_evidence = "github-maintainer-attestation:https://github.com/OWNER/REPOSITORY/issues/NUMBER#issuecomment-ID"
    else:
        authority_id = "replace-with-authority-id"
        reviewers = ["@replace-with-approved-principal"]
        approval_evidence = "github-pr-review:replace-with-review-url-or-id"
    reviewable = [item for item in results if item["status"] == "REVIEW_REQUIRED" and item.get("reviewFingerprint")]
    return [
        {
            "id": f"REVIEW-{index + 1:03d}",
            "rule": finding["rule"],
            "scope": finding["scope"],
            "subjectFingerprint": finding["reviewFingerprint"],
            "ruleDigest": finding["ruleDigest"],
            "decision": "Replace with the accepted semantic judgment.",
            "authorityId": authority_id,
            "reviewedBy": reviewers,
            "approvalEvidence": approval_evidence,
            "authorizedBy": ["architecture/decisions/ADR-XXX.md"],
            "reviewedAtRevision": revision,
            "reviewWhen": ["The reviewed subject or its evidence changes."],
        }
        for index, finding in enumerate(reviewable)
    ]


def waiver_draft(finding: dict[str, Any], existing_ids: Iterable[str]) -> dict[str, Any]:
    """A waiver record for one failing finding, with decision, reason, risk, authority and removal left to people."""
    if finding["status"] != "FAIL" or finding["rule"] in NON_WAIVABLE:
        raise ValueError(f"{finding['rule']} {finding['status']} cannot be waived")
    taken = set(existing_ids)
    number = 1
    while f"WAIVER-{finding['rule']}-{number:03d}" in taken:
        number += 1
    return {
        "id": f"WAIVER-{finding['rule']}-{number:03d}",
        "rule": finding["rule"],
        "ruleDigest": finding["ruleDigest"],
        "scope": finding["scope"],
        "decision": "Replace with the specific accepted deviation; do not claim compliance.",
        "reason": "Replace with the current constraint that prevents correcting the code.",
        "risk": "Replace with the concrete consequence the authority accepts.",
        "authorizedBy": [WAIVER_DECISION_PLACEHOLDER],
        "reviewWhen": ["Replace with the event that ends or reopens this deviation."],
    }
