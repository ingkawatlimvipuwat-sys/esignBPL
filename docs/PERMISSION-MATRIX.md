# Permission matrix (Stage 0-1, plus D-033)

Status: reflects the code at the commit that adds this file. Source of truth for authorization is `backend/src/BplDocs.Domain/Access/DocumentAccessPolicy.cs`; the SQL form used by lists, counts and search is `backend/src/BplDocs.Infrastructure/Persistence/DocumentVisibility.cs` (`VisibleTo`). Both are kept equal by `VisibilityParityTests`.

How to read this file:

- A cell is checked against the actual implementation, not the plan. Where no test exists the cell says **not tested** and why.
- "policy only" means the rule is proved on the pure policy (`DocumentAccessPolicy`) but no API test exercises that actor on that endpoint. The endpoint calls the same policy function, see the "Endpoint" line under each action.
- Denied reads of a single document answer a neutral `404` (`Problems.DocumentNotFound`) for anybody who cannot view it, `403` only for a viewer who lacks the action. That is why every "no" below is "404 or 403", never a different message.
- Actors are loaded fresh from the database on every request (`CurrentActor`, `RequireActiveActorFilter`), so role, membership and disabled-account changes apply to the next request. Proved by `AuthApiTests.Actor_is_reloaded_per_request` and `AdminOrganizationApiTests.Membership_removal_takes_effect_on_the_next_request`.
- Not applicable yet: **signatory** (Stage 3). The policy already lets an assigned signatory view (`DocumentAccessFacts.SignatoryUserIds`; `AccessPolicyMatrixTests.Signatory_sees_assigned_document`, `Excluded_signatory_denied`), but no API assigns signatories in Stage 1, so there is no signatory row below.

## Test abbreviations

All names are `Class.Method`. Namespaces: `BplDocs.Domain.Tests` (APM, ACT, ACTOR) and `BplDocs.Integration.Tests.*`.

| Abbrev | Class | File |
|---|---|---|
| APM | `AccessPolicyMatrixTests` | `backend/tests/BplDocs.Domain.Tests/AccessPolicyMatrixTests.cs` |
| ACT | `ActionPolicyTests` | `backend/tests/BplDocs.Domain.Tests/ActionPolicyTests.cs` |
| ACTOR | `ActorTests` | `backend/tests/BplDocs.Domain.Tests/ActorTests.cs` |
| VIS | `VisibilityParityTests` | `backend/tests/BplDocs.Integration.Tests/Persistence/VisibilityParityTests.cs` |
| DOC | `DocumentApiTests` | `.../Api/DocumentApiTests.cs` |
| SRCH | `SearchApiTests` | `.../Api/SearchApiTests.cs` |
| DL | `DownloadApiTests` | `.../Api/DownloadApiTests.cs` |
| ACC | `AccessApiTests` | `.../Api/AccessApiTests.cs` |
| GATE | `Stage1GateTests` | `.../Api/Stage1GateTests.cs` |
| AUTH | `AuthApiTests` | `.../Api/AuthApiTests.cs` |
| ADM | `AdminApiTests` | `.../Api/AdminApiTests.cs` |
| ADMO | `AdminOrganizationApiTests` | `.../Api/AdminOrganizationApiTests.cs` |
| ADMG | `AdminGuardApiTests` | `.../Api/AdminGuardApiTests.cs` |
| ADMR | `AdminRestrictedRoleApiTests` | `.../Api/AdminRestrictedRoleApiTests.cs` |
| AEX | `AccessExceptionApiTests` | `.../Api/AccessExceptionApiTests.cs` |
| PHY | `PhysicalApiTests` (signers), `SignedScanApiTests` (SCAN), `VerificationApiTests` (VER), `ImportApiTests` (IMP), `WorkListApiTests` (WL), `Stage2GateTests` (GATE2), `PhysicalPolicyTests` (PPOL) | `.../Api/*.cs`, `BplDocs.Domain.Tests/PhysicalPolicyTests.cs` |

`VIS.Sql_filter_matches_domain_policy_for_full_matrix` compares `VisibleTo` with `CanView` for every user in its fixture against every document, including: MD, disabled MD, VP, user-excluded VP, role-excluded VP, department-scoped VP, department admin, creator, creator excluded, auditor via group grant, group-excluded member with a user grant, revoked grantee, tech admin, records admin, enabled and disabled role grants, disabled-role exclusion. It is cited below as "VIS (full matrix)".

## Summary matrix

Reference document: owned by department Finance, created by the **Creator**. "Own dept" = Finance. Registering is evaluated for the Finance department.

Legend: Y = allowed, N = denied (neutral 404 or 403), P = see the note under the action.

Since D-033 (2026-11-04) the seeded MD, VP and technical-administrator roles also carry `ManageAccessExceptions` (manage access and confirm drafts in every department) and `AssignRestrictedRoles` (assign/remove the MD role only, never to themselves).

| Actor | View / search / count | Download / preview | Activity (incl. access changes) | Activity incl. exclusion requests | Manage access | Request exclusion | Decide exclusion request | Add version | Confirm draft | Register in dept |
|---|---|---|---|---|---|---|---|---|---|---|
| MD | Y | Y | Y | Y | Y (D-033) | N | Y (not as target) | N | Y (D-033) | N (needs membership) |
| Disabled MD | N | N | N | N | N | N | N | N | N | N |
| VP | Y | Y | Y | Y | Y (D-033) | N | Y (not as target) | N | Y (D-033) | N (needs membership) |
| Excluded VP (user entry) | N | N | N | N | N | N | N | N | N | N (needs membership) |
| VP excluded by role | N | N | N | N | N | N | N | N | N | N (needs membership) |
| Dept admin, own dept | Y | Y | Y | Y | Y | N | Y (not as target) | Y | Y | Y |
| Dept admin, other dept | N | N | N | N | N | N | N | N | N | N (unless also a member) |
| Records admin | N (no automatic view) | N | N | N (needs view) | Y (D-007) | N | Y (P) | N | N (P) | Y (all depts) |
| Tech admin | N | N | N | N | Y (D-033, without view; self-grant flagged) | N | P | N | N (needs view) | N |
| Creator | Y | Y | Y | N | N | Y | N | Y | N | Y (member) |
| Excluded creator | N | N | N | N | N | N | N | N | N | Y (membership unaffected) |
| Group-granted user | Y | Y | Y | N | N | N | N | N | N | by membership |
| Group-excluded member | N | N | N | N | N | N | N | N | N | by membership |
| Unrelated employee | N | N | N | N | N | N | N | N | N | by membership |
| Disabled user | N | N | N | N | N | N | N | N | N | N |

"by membership" = register is decided by department membership only, independent of the document (`CanRegisterIn`).

## View / search / count

Endpoints: `GET /api/v1/documents` (list, search, counts via `VisibleTo(actor)`), `GET /api/v1/documents/{id}` (`CanView`), `GET /api/v1/my/requests`, `GET /api/v1/my/actions` (both start from `VisibleTo`). Code: `DocumentQueryEndpoints.cs:27,33,48`, `DocumentVisibility.cs:12`.

Generic proofs for "counts and results never include a hidden document": `SRCH.Counts_and_results_exclude_documents_the_actor_cannot_see`, `SRCH.Pagination_total_counts_all_visible_matches_and_pages_do_not_overlap`. Excerpts are only computed for rows that survived `VisibleTo` (`DocumentQueryEndpoints.cs:140`).

| Actor | Result | Proof |
|---|---|---|
| MD | Y, even when excluded | `APM.Md_sees_everything_even_when_excluded`; `ACC.Excluded_vp_loses_access_on_every_surface_md_keeps_it`; `GATE.Stage1_gate` |
| Disabled MD | N | `APM.Disabled_md_sees_nothing`; VIS (full matrix, user `md-off`) |
| VP | Y | `APM.Vp_sees_by_default`; `SRCH.Excluded_vp_cannot_find_a_document_by_title_reference_or_text_but_md_and_other_vp_can` |
| Excluded VP | N on detail, list, search by title, reference and PDF text, activity, access, my actions | `APM.Excluded_vp_is_denied`; `GATE.Stage1_gate`; `DOC.Excluded_vp_gets_404_on_detail_activity_and_version_upload_while_md_and_vp_can_read`; `SRCH.Excluded_vp_cannot_find_a_document_by_title_reference_or_text_but_md_and_other_vp_can`; `ACC.Excluded_vp_loses_access_on_every_surface_md_keeps_it` |
| VP excluded by role | N | `APM.Vp_excluded_by_role_is_denied`; VIS (full matrix, document "vp role excluded") |
| Dept admin, own dept | Y | `APM.Department_admin_sees_own_department_only`; `ACC.Effective_viewers_apply_exclusions_and_report_the_reason` (Nok, via `department_admin`) |
| Dept admin, other dept | N | `APM.Department_admin_sees_own_department_only` (Legal branch); VIS (full matrix, user `multi` cannot see "legal doc") |
| Records admin | N: records administration is not business visibility | `APM.Records_admin_has_no_automatic_visibility`; `ACC.Self_grant_is_flagged_in_the_audit_summary` (records admin gets 404 on the document) |
| Tech admin | N | `APM.Technical_admin_has_no_business_visibility`; `ADM.Tech_admin_cannot_change_document_types_or_see_documents` (list total 0) |
| Creator | Y | `APM.Creator_sees_own_document`; `DOC.Creator_registers_and_sees_document_unrelated_employee_gets_neutral_404` |
| Excluded creator | N | `APM.Excluded_creator_is_denied`; VIS (full matrix, document "creator excluded") |
| Group-granted user | Y | `APM.Group_grant_allows_member`; `ACC.Group_grant_lets_auditor_in_and_effective_viewers_lists_them` |
| Group-excluded member | N, overrides a user grant | `APM.Group_exclusion_overrides_individual_grant`; VIS (full matrix, document "group excluded, user granted") |
| Unrelated employee | N, neutral 404 | `APM.Unrelated_employee_is_denied`; `APM.Department_membership_alone_grants_nothing`; `DOC.Creator_registers_and_sees_document_unrelated_employee_gets_neutral_404` |
| Disabled user | N, every endpoint answers 403 `account_inactive` | `APM.Disabled_creator_is_denied`; `AUTH.Disabled_user_is_forbidden_with_account_inactive` (only `/me`, `/departments`, `/document-types` are exercised; the filter is attached to the whole secured group in `Program.cs`, so other routes are policy only); `ADM.Disabling_a_user_takes_effect_on_their_next_request` |

Other rules covered: individual exclusion overrides a group grant (`APM.Individual_exclusion_overrides_group_grant`), role exclusion beats a user grant (`APM.Role_exclusion_beats_user_grant`), a disabled role still excludes but never grants (`APM.Disabled_role_exclusion_still_denies`, `APM.Disabled_role_grant_does_not_allow`), department-scoped memberships never lift to organisation-wide capabilities (`ACTOR.Department_scoped_membership_never_grants_org_wide_capability`, D-008), a revoked exclusion no longer applies (`VIS.Revoked_exclusion_no_longer_applies`, `ACC.Revoking_restores_access_and_history_is_kept`), unknown principal kinds exclude and never grant (`APM.Unknown_principal_kind_exclusion_denies_and_grant_does_not_allow`).

## Download / preview (file bytes)

Endpoint: `GET /api/v1/documents/{id}/files/{fileId}[?disposition=inline]`, `FileEndpoints.cs:25` (`CanView` first, same neutral 404 also for a file of another document). The audit row is written before any byte is sent (D-024).

| Actor | Result | Proof |
|---|---|---|
| MD | Y | `GATE.Stage1_gate` (MD downloads) |
| Disabled MD, disabled user | N | policy only (`APM.Disabled_md_sees_nothing`); filter-level 403 per View table |
| VP | Y | policy only (`APM.Vp_sees_by_default`); not tested at the file endpoint |
| Excluded VP | N (attachment and inline) | `GATE.Stage1_gate` (404 on the file URL and `?disposition=inline`) |
| VP excluded by role | N | policy only (`APM.Vp_excluded_by_role_is_denied`) |
| Dept admin own / other dept | Y / N | policy only (`APM.Department_admin_sees_own_department_only`); file endpoint test uses a different actor |
| Records admin, Tech admin | N | policy only (View table) |
| Creator | Y | `DL.Allowed_user_downloads_exact_bytes_with_no_store_and_audit`; `DL.Inline_preview_is_sandboxed_and_audited_separately` |
| Excluded creator | N | policy only (`APM.Excluded_creator_is_denied`) |
| Group-granted user | Y (employee granted by user entry, not group) | `GATE.Stage1_gate` (granted employee downloads); group variant policy only |
| Group-excluded member | N | policy only (`APM.Group_exclusion_overrides_individual_grant`) |
| Unrelated employee | N | `DL.Stranger_gets_404_for_file_url` |

Also: unknown disposition is 400 and not audited (`DL.Unknown_disposition_is_400_and_not_audited`); a file id of another document or an unknown file is the same 404 (`DL.File_of_another_document_or_unknown_file_is_404`).

## Activity (history)

Endpoint: `GET /api/v1/documents/{id}/activity`, `DocumentQueryEndpoints.cs:41-42`. Requires `CanView`. Since D-036 access changes (`access.granted`, `access.excluded`, `access.revoked`) are shown in full (who, whom, reason, `selfGrant`) to every viewer, like the exclusion list (D-022). Exclusion-request events (`exclusion*`) are returned only when `CanManageAccess` is also true (D-023). Other events show an allow-listed summary. Downloads and previews appear as `document.downloaded` / `document.previewed` events (access events in the audit sense, visible to everybody who can view).

| Actor | Activity incl. access changes | Activity with exclusion requests | Proof |
|---|---|---|---|
| MD | Y | Y (manages, D-033) | `DOC.Excluded_vp_gets_404_on_detail_activity_and_version_upload_while_md_and_vp_can_read` (MD and VP 200); manage right `AEX.Md_vp_and_tech_admin_manage_access_across_departments_and_viewers_see_it_in_history` |
| VP | Y | Y unless excluded | same as MD |
| Excluded VP / role-excluded / excluded creator / group-excluded / unrelated / tech / disabled | N / N | N | `DOC.Excluded_vp_gets_404_on_detail_activity_and_version_upload_while_md_and_vp_can_read`; `GATE.Stage1_gate` (activity, access, effective all 404); others policy only |
| Dept admin, own dept | Y | Y | `DOC.Activity_shows_access_changes_to_viewers_hides_exclusion_requests_and_summaries_are_allow_listed` (fin-admin sees `access.excluded`); `ACC.Creator_cannot_exclude_directly_but_can_request_and_admin_applies` |
| Dept admin, other dept | N | N | policy only (`APM.Department_admin_sees_own_department_only`) |
| Records admin | N | N: needs view, and has none unless granted | `APM.Records_admin_has_no_automatic_visibility`; not tested at the activity endpoint |
| Creator | Y (sees grants, exclusions and who made them) | N | `DOC.Activity_shows_access_changes_to_viewers_hides_exclusion_requests_and_summaries_are_allow_listed`; `AEX.Md_vp_and_tech_admin_manage_access_across_departments_and_viewers_see_it_in_history`; `DOC.Detail_lists_versions_and_permission_hints_and_activity_is_newest_first` |
| Group-granted user | Y | N | policy only (`APM.Group_grant_allows_member`); not tested at the activity endpoint |
| Target of an exclusion request | Y if otherwise allowed, but never sees the request's own events | N | `ACC.Target_of_an_exclusion_request_cannot_see_or_decide_it_but_another_admin_can` |

## Manage access (grant, exclude, revoke, read exclusions)

Endpoints: `AccessEndpoints.cs`, gate `AccessRules.RequireManageAsync` (`AccessRules.cs:25-26`): manager proceeds; viewer without the capability gets 403; everyone else gets a neutral 404. `CanManageAccess` = active, not excluded, and (RecordsAdministration, ManageAccessExceptions (D-033) or administrator of the document's department). Records administrators and technical administrators need not be able to view (D-007, D-033); a self-grant is allowed and flagged `selfGrant` in the audit summary, which every viewer sees.

| Actor | Result | Proof |
|---|---|---|
| MD | Y across departments (D-033) | `AEX.Md_vp_and_tech_admin_manage_access_across_departments_and_viewers_see_it_in_history`; `ACT.Md_can_view_but_not_manage_access_without_capability` (an MD-like actor *without* the capability still cannot) |
| Disabled MD, disabled user | N | policy only (`CanManageAccess` requires `IsActive`); `ADM.Disabling_a_user_takes_effect_on_their_next_request` |
| VP | Y across departments (D-033) | `AEX.Md_vp_and_tech_admin_manage_access_across_departments_and_viewers_see_it_in_history`; `ACT.Access_exception_manager_manages_and_confirms_across_departments_but_cannot_register_there` |
| Excluded VP, role-excluded VP | N | `AEX.Excluded_vp_cannot_manage_or_confirm`; `ACT.Excluded_access_exception_manager_cannot_manage` |
| Dept admin, own dept | Y | `ACT.Dept_admin_manages_access_in_own_department`; `ACC.Excluded_vp_loses_access_on_every_surface_md_keeps_it`; `ACC.Group_grant_lets_auditor_in_and_effective_viewers_lists_them` |
| Dept admin, other dept | N | **not tested**: no test calls an access endpoint as an administrator of another department. The rule is the single predicate `actor.AdminDepartmentIds.Contains(doc.DepartmentId)` in `CanManageAccess`, also proved for view and add-version (`ACT.Dept_admin_cannot_add_version_in_other_department`) |
| Excluded dept admin | N | `ACT.Excluded_dept_admin_cannot_manage` |
| Records admin | Y across departments, without view | `ACT.Records_admin_manages_access_across_departments`; `ACC.Self_grant_is_flagged_in_the_audit_summary` |
| Tech admin | Y across departments, without view (D-033) | `AEX.Md_vp_and_tech_admin_manage_access_across_departments_and_viewers_see_it_in_history`; `AEX.Tech_admin_cannot_see_documents_but_a_self_grant_works_and_is_flagged_for_everyone`; `ACT.Access_exception_manager_without_view_capability_still_cannot_view` |
| Creator | N (may only request) | `ACT.Creator_can_request_exclusion_but_not_manage_access`; `ACC.Creator_cannot_exclude_directly_but_can_request_and_admin_applies` (403) |
| Excluded creator | N | policy only |
| Group-granted user, group-excluded member | N | policy only |
| Unrelated employee | N, neutral 404 | `ACC.Viewers_who_cannot_manage_see_policy_and_grants_but_only_a_count_of_exclusions` (employee gets 404 on `/access`); `ACC.Bad_enums_and_unauthorised_callers` |

Reading `/access`: every viewer sees the policy summary, active grants and the exclusion list (D-022, confirmed 2026-11-04 for cross-checking); the excluded person gets 404. Test: `ACC.Viewers_who_cannot_manage_see_policy_grants_and_the_exclusion_list`. Pending exclusion requests remain manager-only (D-023).

## Request exclusion

Endpoint: `POST /api/v1/documents/{id}/exclusion-requests`, `ExclusionRequestEndpoints.cs:32-33`. `CanRequestExclusion` = `CanView` and creator (D-003).

| Actor | Result | Proof |
|---|---|---|
| Creator | Y | `ACT.Creator_can_request_exclusion_but_not_manage_access`; `ACC.Creator_cannot_exclude_directly_but_can_request_and_admin_applies` |
| Excluded creator | N | `ACT.Excluded_creator_cannot_add_version_or_request_exclusion` |
| Dept admin, own dept (not creator) | N (403) | `ACC.Exclusion_request_rules_md_target_decline_note_and_non_creator` |
| Unrelated employee | N (neutral 404) | `ACC.Exclusion_request_rules_md_target_decline_note_and_non_creator` |
| Requesting against an MD | 409 `md_cannot_be_excluded` | `ACC.Exclusion_request_rules_md_target_decline_note_and_non_creator` |
| MD, VP, excluded VP, role-excluded VP, other dept admin, records admin, tech admin, group-granted, group-excluded, disabled | N | policy only: none of them is the creator in the fixtures, and `CanRequestExclusion` is `CanView && CreatorId == actor.UserId`. A VP or MD that created a document is not a Stage 1 scenario (they cannot register without membership: `ACT.Md_cannot_add_version_or_register_without_membership`) |

## Decide an exclusion request (apply / decline)

Endpoints: `POST /api/v1/exclusion-requests/{rid}/apply|decline`, `ExclusionRequestEndpoints.cs` `ApplyAsync` / `DeclineAsync`. Requires `CanManageAccess` (`RequireManageAsync`); the target of the request gets 403 `conflict_of_interest` and never sees the request (list, my actions, activity) (D-023). The requester (creator) cannot decide.

| Actor | Result | Proof |
|---|---|---|
| Dept admin, own dept (not the target) | Y | `ACC.Creator_cannot_exclude_directly_but_can_request_and_admin_applies`; `ACC.Exclusion_request_rules_md_target_decline_note_and_non_creator`; `ACC.Target_of_an_exclusion_request_cannot_see_or_decide_it_but_another_admin_can` (other admin) |
| Dept admin who is the target | N, 403 `conflict_of_interest`, request invisible | `ACC.Target_of_an_exclusion_request_cannot_see_or_decide_it_but_another_admin_can` |
| Records admin | Y by policy (`CanManageAccess`) | **not tested** through the exclusion-request endpoints; the underlying manage right is proved by `ACT.Records_admin_manages_access_across_departments` and `ACC.Self_grant_is_flagged_in_the_audit_summary` |
| Creator (requester) | N (403) | `ACC.Creator_cannot_exclude_directly_but_can_request_and_admin_applies` (apply as requester is 403) |
| Applying when the target became MD or inactive | 409 `target_no_longer_eligible`, request closed as Declined | `ACC.Apply_for_a_target_who_is_no_longer_eligible_is_409_and_declines_the_request` |
| MD, VP (any), dept admin of another department, tech admin, group-granted, group-excluded, unrelated, disabled | N | policy only (`CanManageAccess`); the unrelated-employee case on the request endpoints is not tested |

## Add version

Endpoint: `POST /api/v1/documents/{id}/versions`, `DocumentCommandEndpoints.cs:90-91`. `CanAddVersion` = `CanView` and (creator or administrator of the document's department). Not even an MD or VP adds versions.

| Actor | Result | Proof |
|---|---|---|
| Creator | Y | `ACT.Creator_and_dept_admin_can_add_version_vp_cannot`; `DOC.Detail_lists_versions_and_permission_hints_and_activity_is_newest_first` (creator uploads v2) |
| Dept admin, own dept | Y | `ACT.Creator_and_dept_admin_can_add_version_vp_cannot` |
| Dept admin, other dept | N | `ACT.Dept_admin_cannot_add_version_in_other_department` |
| VP | N | `ACT.Creator_and_dept_admin_can_add_version_vp_cannot` |
| MD | N | `ACT.Md_cannot_add_version_or_register_without_membership` |
| Excluded creator | N | `ACT.Excluded_creator_cannot_add_version_or_request_exclusion` |
| Unrelated employee | N (404) | `DOC.Detail_lists_versions_and_permission_hints_and_activity_is_newest_first` (stranger posts v3) |
| Excluded VP, role-excluded VP, records admin, tech admin, group-granted, group-excluded, disabled | N | policy only (`CanAddVersion` needs `CanView` and creator or department admin). Note the test name `DOC.Excluded_vp_gets_404_on_detail_activity_and_version_upload_while_md_and_vp_can_read` mentions version upload but its body calls `/confirm`, not `/versions` |

New versions never overwrite earlier ones: `UploadServiceTests.Adding_a_version_never_overwrites_the_previous_file`.

## Confirm draft registration

Endpoint: `POST /api/v1/documents/{id}/confirm`, `DocumentCommandEndpoints.cs:116-117`. Order: `CanView` (else neutral 404), then `CanConfirmRegistration` (= `CanManageAccess`, else 403), then status must be Draft (409 otherwise) and the concurrency token must match (409). After the draft check the signing method is validated against the document type (D-034, `SigningMethodApiTests`).

| Actor | Result | Proof |
|---|---|---|
| Dept admin, own dept | Y | `DOC.Dept_admin_confirms_draft_with_concurrency_check`; `ACT.Only_dept_admin_or_records_admin_confirms_drafts` |
| Creator | N (403) | `DOC.Dept_admin_confirms_draft_with_concurrency_check` (creator 403); `ACT.Only_dept_admin_or_records_admin_confirms_drafts` |
| Excluded VP | N (404) | `DOC.Excluded_vp_gets_404_on_detail_activity_and_version_upload_while_md_and_vp_can_read` (body posts `/confirm`) |
| Records admin | policy Y, API N unless the records admin can also view | The endpoint checks view first (`DocumentCommandEndpoints.cs:116`), and a records admin has no automatic view, so the API answers 404. Policy: `ACT.Only_dept_admin_or_records_admin_confirms_drafts` covers dept admin and creator only. **Not tested** for records admin at API or policy level. Treat as a gap (see Known gaps) |
| MD, VP (D-033) | Y in every department (VP unless excluded) | `AEX.Vp_confirms_a_draft_in_another_department_and_the_creator_sees_who_did_it` (also in My actions); `AEX.Excluded_vp_cannot_manage_or_confirm` |
| Tech admin | N (404: confirming needs view) | `AEX.Tech_admin_cannot_see_documents_but_a_self_grant_works_and_is_flagged_for_everyone` |
| Other dept admin, group-granted, group-excluded, unrelated, disabled | N | policy only (`CanManageAccess` has no path for them) |

## Assign or remove the MD role (D-033)

Endpoints: `POST/GET/DELETE /api/v1/admin/memberships` (`AdminOrganizationEndpoints.cs`). Records administrators manage every membership as before. A holder of `AssignRestrictedRoles` without records administration (MD, VP, technical administrator) sees and changes only organisation-wide memberships of restricted roles (the MD role); other roles answer 403, other memberships are not listed and their removal answers 404. Nobody may assign a role that needs `AssignRestrictedRoles` to themselves (403 `self_assignment`, audited as `admin.restricted_role_denied` with operation `self_assign`). The last active MD, assign-restricted, system or records administrator cannot be removed or deactivated (409 `last_holder`).

| Actor | Result | Proof |
|---|---|---|
| MD, VP, tech admin | Y for the MD role only | `AEX.Md_vp_and_tech_admin_assign_and_remove_the_md_role_but_only_that_role` |
| Anyone, to themselves | N (403 `self_assignment`, audited) | `AEX.Nobody_can_give_a_restricted_role_to_themselves_and_the_attempt_is_audited` |
| Employee | N (403) | `AEX.Md_vp_and_tech_admin_assign_and_remove_the_md_role_but_only_that_role` |
| Last records administrator | cannot be removed or deactivated | `ADMG.Last_holder_of_md_or_records_administration_cannot_be_removed_or_deactivated` |

## Paper signing (Stage 2)

Endpoints: `PhysicalEndpoints.cs`. Every endpoint first requires `CanView` (neutral 404 otherwise). "Paper admin" = administrator of the document's department, or records administrator, who can view it (`CanSubmitSignedScan` / `CanVerifyPhysical`).

| Actor | Read signers / paper record | Edit expected signers | Upload signed scan | Verify / return | Record custody | Proof |
|---|---|---|---|---|---|---|
| Dept admin, own dept | Y | Y (Draft, AwaitingSignatures, ReturnedForCorrection) | Y | Y, but not their own upload while another checker exists (D-037 Q1) | Y | PPOL.*, SCAN.*, VER.`Uploader_cannot_verify_when_another_checker_exists`, VER.`Custody_can_be_updated_later_and_history_is_kept` |
| Records admin with view (granted) | Y | Y (as above) | Y | Y; sole checker may verify own upload, flagged | Y | PPOL.`Records_admin_needs_view_access_too`, VER.`Sole_eligible_checker_may_verify_their_own_upload_and_it_is_flagged` |
| Records admin without view | N (404) | N | N | N | N | PPOL.`Records_admin_needs_view_access_too` |
| Creator | Y | Y while Draft only | N (403) | N (403) | N (403) | PHY.`Creator_cannot_edit_after_confirmation_but_the_admin_can_until_the_scan_is_in`, SCAN.`Only_paper_admins_may_upload_and_the_scan_follows_view_rules`, VER.`Non_checkers_cannot_verify_and_non_viewers_get_404` |
| MD, VP (incl. D-033 exception managers) | Y | N (403) | N (403) | N (403) | N (403) | PPOL.`Others_cannot_submit_or_verify`, SCAN/VER rights tests |
| Excluded admin / excluded VP | N (404) | N | N | N | N | PPOL.`Excluded_dept_admin_cannot_submit_or_verify`, WL.`Excluded_admin_sees_no_work_for_that_document` |
| Listed expected signer (company person) without other rights | N (404): listing gives no access (D-037 Q4) | N | N | N | N | PHY.`Listing_a_company_person_gives_them_no_access` |
| Unrelated employee | N (404) | N | N | N | N | PHY.`Who_may_edit_and_removal_keeps_history`, VER.`Non_checkers_cannot_verify_and_non_viewers_get_404` |

QR reference lookup (`GET /documents/by-reference/{reference}`): viewers get the id; everyone else the same 404 as an unknown reference (WL.`Reference_lookup_answers_only_people_who_may_view`). Signed-scan files download through the ordinary file endpoint with the same view rules (SCAN.`Only_paper_admins_may_upload_and_the_scan_follows_view_rules`).

## Register in a department

Endpoint: `POST /api/v1/documents`, `DocumentCommandEndpoints.cs:55`. `CanRegisterIn(actor, departmentId)` = active and (member of, administrator of, or RecordsAdministration). Document-level rules do not apply because the document does not exist yet.

| Actor | Result | Proof |
|---|---|---|
| Creator (member of Finance) | Y for Finance, N for Legal | `ACT.Register_requires_membership_or_admin_of_department`; `DOC.Cannot_register_into_department_without_membership` (403 `forbidden_department`) |
| Dept admin | Y for own department | `ACT.Register_requires_membership_or_admin_of_department` (admin path is `CanRegisterIn` second clause); not tested separately for an admin who is not a member |
| Records admin | Y for every department | `ACT.Register_requires_membership_or_admin_of_department` |
| MD | N without membership | `ACT.Md_cannot_add_version_or_register_without_membership` |
| Disabled user / disabled MD | N | `ACT.Register_requires_membership_or_admin_of_department` (inactive member); `AUTH.Disabled_user_is_forbidden_with_account_inactive` |
| VP, tech admin | N without membership (D-033 does not add registration) | `AEX.Employee_cannot_manage_access_and_vp_cannot_register_in_other_departments`; `ACT.Access_exception_manager_manages_and_confirms_across_departments_but_cannot_register_there` |
| Excluded actors, group actors, unrelated employee | Same as their department membership; exclusions on a document do not affect registering | policy only |

Idempotent retry of a registration returns the same document: `DOC.Retry_with_same_key_returns_same_document_and_different_content_conflicts`.

## Admin settings, by area

Endpoints and gates (`backend/src/BplDocs.Api/Endpoints/Admin*.cs`, `AdminSupport.cs`):

| Area | Endpoints | Who may | Proof |
|---|---|---|---|
| Departments (list, create, edit, deactivate) | `/admin/departments` | RecordsAdministration only (`RequireRecords`) | `ADMO.Departments_and_types_validate_are_unique_audited_and_deactivation_blocks_registration` (records admin); denial for other actors **not tested** for departments specifically; same gate as document types |
| Document types | `/admin/document-types` | RecordsAdministration only | `ADM.Tech_admin_cannot_change_document_types_or_see_documents` (tech admin 403); `ADMO.Departments_and_types_validate_are_unique_audited_and_deactivation_blocks_registration` |
| Roles (list, rename, enable) | `/admin/roles` | RecordsAdministration only; restricted or MD-carrying roles additionally need AssignRestrictedRoles (D-026); protected roles cannot be disabled | `ADMO.Role_edit_changes_names_and_enabled_only`; `ADMR.Records_only_role_cannot_assign_remove_or_edit_privileged_roles_and_is_audited`; `ADMG.Protected_roles_cannot_be_disabled_and_a_second_holder_allows_removal` |
| Memberships (list, add, remove) | `/admin/memberships` | RecordsAdministration (all) or a department administrator for their own departments and capability-free, unrestricted roles only | `ADMO.Department_admin_manages_only_employee_memberships_of_own_department`; `ADMO.Capabilities_that_are_global_cannot_be_department_scoped`; `ADMO.Membership_removal_takes_effect_on_the_next_request`; `ADM.Only_records_admin_with_restricted_capability_can_assign_md`; `ADMG.Cannot_lock_yourself_out`; `ADMG.Last_holder_of_md_or_restricted_assignment_cannot_be_removed_or_deactivated` |
| Users (list, activate/deactivate) | `/admin/users` | SystemAdministration or RecordsAdministration (`CanAdministerUsers`) | `ADM.Disabling_a_user_takes_effect_on_their_next_request` (records admin); `ADMG.Last_system_administrator_cannot_be_removed_or_deactivated`; tech admin listing users: **not tested** |
| Admin audit (`admin.*` events) | `/admin/audit` | RecordsAdministration only | `ADMO.Audit_lists_admin_events_only_and_is_paged` |

| Actor | Departments / types / roles / audit | Memberships | Users |
|---|---|---|---|
| MD, VP, creator, group users, unrelated, excluded actors | N (403) | N (403) | N (403) |
| Dept admin, own dept | N | Y (own departments, restricted roles excluded) | N |
| Dept admin, other dept | N | N for that department | N |
| Records admin | Y | Y | Y |
| Tech admin | N (`ADM.Tech_admin_cannot_change_document_types_or_see_documents`) | N | Y by policy (not tested) |
| Disabled user | N (403 `account_inactive`) | N | N |

Denials for MD, VP, creator and unrelated actors on the admin endpoints are policy only: no test calls `/admin/*` as those actors, apart from the department-admin and tech-admin cases listed above.

## Stage 3: electronic signing (route and signing actions)

Policy: `DocumentAccessPolicy` (`CanEditRoute`, `CanReleaseStage`, `CanReplaceSigner`, `CanFinaliseRoute`, `CanResume`, `CanSuggestRoute`, `CanSign`, `CanReject`, `CanHandOver`, `CanReturn`) plus `RouteRules` (which place, whether its stage is open). "Route admin" = department admin of the document's department, or records administrator who can view it. Everything below also needs view; exclusion and a disabled account always win; non-viewers get the neutral 404.

| Action | MD | VP | Dept admin (own dept) | Records admin with view | Creator | Signer on the route | Other viewer | Tests |
|---|---|---|---|---|---|---|---|---|
| See the route (`GET /route`, `GET /signatures`) | yes | yes unless excluded | yes | yes | yes | yes | yes | `RouteApiTests.Admin_builds_a_route...`, `Non_viewers_get_the_neutral_404...` |
| Suggest signers in a draft (`PUT /route`) | no | no | yes | yes | yes (draft only) | no | no | `RouteApiTests.Creator_may_suggest...`, `Others_cannot_build_a_route`, `ElectronicPolicyTests.Creator_may_suggest_signers_only_while_draft` |
| Place signature spots | no | no | yes | yes | no | no | no | `RouteApiTests.Creator_may_suggest...` (403), `Spots_must_lie_inside_an_existing_page` |
| Add / replace / remove a signer, open a stage, mark final, new signing round | no | no | yes | yes | no | no | no | `ElectronicPolicyTests.Route_administration_matrix`; `RouteApiTests.Late_addition...`, `Admin_replaces...`, `Removing_a_signer...`, `Manual_mode...`; `FinalisationTests.Adding_a_signer_after_completion...` |
| Sign | only own open place | only own open place | only own open place | only own open place | only own open place | yes, own place, stage open, spot placed, content current, identity fresh | no | `SigningApiTests` (all), `ElectronicPolicyTests.Seeing_everything_is_not_a_right_to_sign`, `Stage3GateTests.Gate_2` |
| Return for correction | no | no | yes | yes | no | yes, before signing | no | `CorrectionApiTests.Who_may_return` |
| Reject | no | no | no | no | no | yes, before signing | no | `CorrectionApiTests.Reject_is_final...` |
| Hand over own place | no | no | no | no | no | yes, before signing, not paused | no | `HandOverAndExclusionApiTests` |
| Continue after a return (`/resume`) | no | no | yes | yes | no | no | no | `CorrectionApiTests.Resume_without_a_content_change...` |
| Upload a corrected version | no | no | yes | no (D-038) | yes | no | no | `CorrectionApiTests.Corrected_content_needs_fresh_signatures...` (admin); creator path is policy only |
| Exclude a person who is on the route | refused (409) unless removed in the same step | same | may remove-and-exclude | may remove-and-exclude | n/a | n/a | n/a | `HandOverAndExclusionApiTests.Excluding_a_person_on_the_route...`, `Only_route_admins...` |
| Own saved signature (`/me/signature`) | self | self | self | self | self | self | self | `SigningApiTests.Saved_signature_can_be_stored_used_replaced_and_removed` |

"MD" and "VP" columns assume the person holds no place on the route; when they do, the "Signer" column applies to them like anyone else. Not tested at the API: a records administrator running a route (policy test only); the creator uploading the corrected version after a return.

## Known gaps in the matrix (no test today)

1. Dept admin of another department calling an access endpoint, an exclusion-request endpoint, or the activity endpoint (rule is the same predicate that is tested for view and add-version).
2. Records admin deciding an exclusion request, and records admin confirming a draft (API answers 404 without view; policy test covers neither).
3. Most "download / preview" cells other than creator, stranger, excluded VP and MD are policy only.
4. Disabled-account 403 is asserted on three routes; the filter is on the whole secured group but not asserted per route.
5. Admin endpoints are not probed as MD, VP, creator or unrelated employee.
6. Group-granted and group-excluded users are exercised at the API only for view (`ACC.Group_grant_lets_auditor_in_and_effective_viewers_lists_them`); group exclusion at the API is not tested (domain and parity only).

Fixing any of these is a test addition, not a code change, because the policy is shared.
