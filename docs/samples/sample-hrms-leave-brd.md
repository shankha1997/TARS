# BRD – HRMS Leave Apply Module (v1.2)

**Module:** Leave Apply  |  **Route:** /hr/leave-apply  |  **Owner:** Team - Rahul Sharma  |  **Phase:** 1

## 1. Purpose
Allow employees to apply for leave online, see their available balance, and route the request to the reporting manager for approval.

## 2. Business Rules
- BR-LA-01: The Leave Apply page must load the employee's current leave balance for every leave type on page open.
- BR-LA-02: The Leave Type dropdown must list all leave types configured for the employee's grade (Casual, Sick, Earned, Comp-Off). An empty Leave Type dropdown is a defect.
- BR-LA-03: Sick Leave cannot be applied for future dates. Sick Leave can only be applied for the current date or up to 7 days in the past.
- BR-LA-04: Casual Leave must be applied at least 1 working day in advance and cannot exceed 3 consecutive days.
- BR-LA-05: On clicking Submit, the system must save the leave request with status "Pending Approval" and notify the reporting manager by email.
- BR-LA-06: Half-day leave is allowed only for Casual Leave and Comp-Off.
- BR-LA-07: Export of leave history to Excel or PDF is out of scope for Phase 1 and will be considered in Phase 2 reporting.
- BR-LA-08: A medical certificate upload is mandatory when Sick Leave exceeds 2 consecutive days.

## 3. Validations & Messages
- Reason field is mandatory (minimum 10 characters).
- From Date must be less than or equal to To Date.
- If the balance is insufficient, the system must block submission with the message "Insufficient leave balance".

## 4. APIs
- GET /api/leave/types?employeeId={id} – returns leave types for the employee's grade.
- GET /api/leave/balance?employeeId={id} – returns balances per leave type.
- POST /api/leave/apply – creates a leave request; returns 201 with the request id.

## 5. Out of Scope (Phase 1)
- Leave history export, bulk leave upload, and leave encashment.
