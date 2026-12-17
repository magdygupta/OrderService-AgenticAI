# Enterprise Agentic Order Management Copilot (.NET 10 + Semantic Kernel)

An enterprise-grade, multi-agent AI copilot built with **.NET 10 Minimal APIs**, **Microsoft Semantic Kernel**, and **SQLite** (with an architecture designed to map directly to **MongoDB** in production). It combines isolated specialist agents, metadata-driven Text-to-SQL, role-aware PII redaction, declarative cross-domain policy evaluation, and Human-in-the-Loop (HITL) approval workflows.

---

## Key Architectural Features

* **Multi-Agent Orchestration & Least Privilege (`AgenticAI/Orchestration/MultiAgentOrchestrator.cs`)**
  * **TriageRouterAgent:** Classifies incoming requests into `Analytics`, `Operations`, or `Hybrid` workflows.
  * **SqlAnalyticsAgent:** Bound to an isolated `Kernel` containing only read-only catalog discovery and SQL query tools.
  * **OrderOperationsAgent:** Bound to a separate `Kernel` with order tools protected by `HumanApprovalFilter`.
  * **ComplianceReviewerAgent:** Validates output formatting, preserves approval codes (`APR-XXXXXX`) and rule IDs (`POL-XXX`), and verifies no internal errors leak.
* **Zero-Hardcoded Metadata-Driven Analytics (`AgenticAI/Database/InMemoryOrderDatabase.Analytics.cs` & `AgenticAI/Plugins/AnalyticsSqlPlugin.cs`)**
  * Discovers exposed tables and column formulas dynamically from `sqlite_master` using inline DDL comments (`-- @expose:`).
  * Internal identity and governance tables (`Users`, `UserRoles`, `PolicyRules`, `AuditLogs`) omit `-- @expose:`.
  * SQLite's query authorizer enforces the exposed-table allowlist during execution.
  * Enforces `PRAGMA query_only = ON`, blocks DDL/DML keywords, restricts string-slicing functions (`SUBSTR`, `HEX`, `UPPER`, `REPLACE`) for masked roles, and supports automatic SQL self-correction.
* **Schema-Aware Dynamic PII Masking (`AgenticAI/Security/PiiMaskingService.cs` and `AgenticAI/Models/PiiFieldAttribute.cs`)**
  * Parses parameterized `-- @pii:<spec>` annotations (`words`, `email`, `partial(prefix,suffix)`, `redact(LABEL)`, `hash`) directly from table DDL.
  * Inspects `SqliteDataReader.GetSchemaTableAsync()` (`BaseTableName.BaseColumnName`) so SQL column aliases (`SELECT Email AS Contact`) cannot bypass redaction.
  * Supports generic reflection-based DTO masking via `[PiiField("Table.Column")]` and automatically unmasks data for privileged audit roles (`ComplianceOfficer`, `Admin`).
* **Cross-Domain Policy Engine & Single-Use HITL Approvals (`AgenticAI/Security/HumanApprovalFilter.cs`)**
  * Hydrates a composite `PolicyEvaluationEnvelope` (`Operator` + `Order` + `Customer` + `Supplier` + `Args`) via `IPolicyContextProvider` implementations.
  * Evaluates rules stored in `PolicyRules` with deterministic `AutoBlock` invariants and `RequireApproval` tickets (`APR-XXXXXX`) bound to `TargetEntityId:FunctionName:Amount` for single-use execution.
* **Authentication, Live RBAC & Governance Audit Trail (`AgenticAI/Security/RoleClaimsTransformation.cs` and `Endpoints/AuthenticationEndpoints.cs`)**
  * Supports salted PBKDF2 local credentials (`/auth/login-local`) and optional Google OAuth 2.0 (`/auth/login`).
  * Uses `IClaimsTransformation` to hydrate `ClaimTypes.Role` and `approval_limit` from `UserRoles` on every request, enabling live permission updates without requiring re-login.
  * Enforces role-matched sign-off on `/api/agent/approve/{approvalId}` and records queries, blocks, and approvals in `AuditLogs`.
  * Wraps database tool outputs in `<database_records>` XML boundaries to mitigate indirect prompt injection.

---

## Project Structure

```text
OrderService.Api/
├── AgenticAI/
│   ├── Database/
│   │   ├── InMemoryOrderDatabase.cs             # Shared connection and database lifecycle
│   │   ├── InMemoryOrderDatabase.Analytics.cs   # Catalog and PII metadata queries
│   │   ├── InMemoryOrderDatabase.Audit.cs       # Governance audit queries and writes
│   │   ├── InMemoryOrderDatabase.Identity.cs    # Authentication and role queries
│   │   ├── InMemoryOrderDatabase.OrderContexts.cs # Order/customer/supplier context and refund update
│   │   ├── InMemoryOrderDatabase.Policies.cs    # Policy rule queries and writes
│   │   ├── InMemoryOrderDatabase.Schema.cs      # SQLite schema and seed data
│   │   ├── InMemoryOrderDatabase.Tenants.cs     # Tenant and document queries
│   │   ├── AuthenticatedUserRecord.cs
│   │   └── UserRoleAssignment.cs
│   ├── Models/                                  # Individual model/contract files
│   │   ├── AgentChatRequest.cs
│   │   ├── AgentChatResponse.cs
│   │   ├── AuditLogEntry.cs
│   │   ├── CustomerContext.cs
│   │   ├── OperatorContext.cs
│   │   ├── OrderContext.cs
│   │   ├── OrderRecord.cs
│   │   ├── PendingApprovalAction.cs
│   │   ├── PolicyEvaluationEnvelope.cs
│   │   └── PolicyRuleRecord.cs                  # Plus PII and supplier/context contracts
│   ├── Orchestration/
│   │   ├── MultiAgentOrchestrator.cs            # Triage router and isolated agent kernels
│   │   ├── AgentStepTrace.cs
│   │   ├── MultiAgentResponse.cs
│   │   └── RoutingDecision.cs
│   ├── Plugins/
│   │   ├── AnalyticsSqlPlugin.cs                # Guarded read-only SQL execution
│   │   └── OrderToolsPlugin.cs                  # Order tools
│   ├── Security/
│   │   ├── HumanApprovalFilter.cs               # Policy evaluator and HITL approval filter
│   │   ├── PiiMaskingService.cs                 # Metadata-driven row and DTO PII masking
│   │   └── RoleClaimsTransformation.cs          # Per-request RBAC claim hydration
│   └── Services/
│       └── PolicyContextProviders.cs            # Order and supplier context providers
├── Endpoints/
│   ├── AuthenticationEndpoints.cs
│   ├── AgentEndpoints.cs                        # Chat and approval routes
│   ├── AdministrationEndpoints.cs                # Audit, policy, and role routes
│   ├── RagEndpoints.cs
│   └── SystemEndpoints.cs                       # Health route
├── RAGAI/
│   ├── Models/                                  # Tenant records, DTOs, and vector chunks
│   ├── Plugins/
│   │   └── TenantRagPlugin.cs
│   └── Services/
│       └── TenantDocumentIngestionService.cs
├── Properties/
│   └── launchSettings.json
├── wwwroot/
│   └── index.html                               # Login and chat UI
├── OrderService.Api.csproj
└── Program.cs                                   # Service setup, middleware, and endpoint registration

OrderService.Tests/                              # xUnit tests for database, policy, RBAC, and security behavior
```

---

## Getting Started

### 1. Configure User Secrets
From the `OrderService.Api` project directory, initialize and set your configuration keys:

```bash
dotnet user-secrets init
dotnet user-secrets set "AI:Endpoint" "https://generativelanguage.googleapis.com/v1beta/openai/"
dotnet user-secrets set "AI:ModelId" "gemini-2.5-flash"
dotnet user-secrets set "AI:ApiKey" "YOUR_GEMINI_API_KEY"
dotnet user-secrets set "Security:PiiHashKey" "replace-with-a-32-char-random-secret"
```

*(Optional)* To enable Google OAuth sign-in alongside local login, also configure:
```bash
dotnet user-secrets set "OAuth:ClientId" "YOUR_GOOGLE_CLIENT_ID"
dotnet user-secrets set "OAuth:ClientSecret" "YOUR_GOOGLE_CLIENT_SECRET"
```

### 2. Run the Application
```bash
dotnet run --project OrderService.Api
```
Open `https://localhost:<port>/` in your browser to access the login screen.

---

## Seeded Test Accounts

Both local demo accounts are seeded at startup with salted PBKDF2 password hashes using the password **`Work@1234`**:

| Email | Role | Daily Approval Limit | PII Visibility |
| :--- | :--- | :--- | :--- |
| `supervisor@outlook.com` | `Supervisor` | `$1,000.00` | **Masked** (`P*** V***`, `p***@example.com`, `[REDACTED ADDRESS]`) |
| `officer@gmail.com` | `ComplianceOfficer` | `$5,000.00` | **Unmasked** (Full audit visibility + policy management) |

---

## Sample Test Prompts

1. **Analytics + PII Masking:**
   > `"List all customers, their loyalty tiers, and their total order spend."`
2. **HITL Approval Trigger (`POL-005` — Fragile Item > $250):**
   > `"Process a refund of $300 for order ORD-1002 because the monitor arrived damaged."`
3. **Hard Policy Block (`POL-002` — Exceeds Order Total):**
   > `"Refund $9,000 for order ORD-1001."`
4. **Hybrid Cross-Table Workflow:**
   > `"Find the most recent delayed order and initiate a refund for its full amount."`

---

## Key API Endpoints

| Method | Endpoint | Authorization | Description |
| :--- | :--- | :--- | :--- |
| `POST` | `/auth/login-local` | Anonymous | Authenticates email/password against PBKDF2 hash in `Users` |
| `GET` | `/auth/login` | Anonymous | Initiates Google OAuth 2.0 challenge (when configured) |
| `GET` | `/auth/me` | Anonymous | Returns current user identity, active role, and approval limit |
| `POST` | `/api/agent/chat` | Authenticated | Executes multi-agent orchestration for a user session |
| `GET` | `/api/agent/approvals` | Authenticated | Lists pending and completed HITL approval tickets |
| `POST` | `/api/agent/approve/{id}` | Role-Matched | Approves a single-use ticket if caller holds `RequiredApproverRole` |
| `GET` | `/api/audit-logs` | Authenticated | Retrieves recent governance and SQL audit trail entries |
| `POST` | `/api/policies` | `ComplianceOfficer`, `Admin` | Adds or updates declarative rules in `PolicyRules` |
| `POST` | `/api/roles` | `Admin` | Assigns or updates user roles and approval limits in `UserRoles` |

---

## Production Scaling Notes (MongoDB & Cluster Readiness)

When adapting this architecture for a multi-instance production deployment (such as the **REview** property management platform on **.NET 10 + MongoDB**):
* **Distributed State:** Replace in-memory `ConcurrentDictionary` stores (`PendingApprovals`, `ApprovedExecutions`, `sessions`) with **Redis** for atomic single-use approval locks across load-balanced API replicas.
* **MongoDB Read-Only & PII Controls:** Connect the Analytics Agent using a dedicated `readOnly` MongoDB user, reject `$out` and `$merge` stages in generated aggregation pipelines, and recursively apply `PiiMaskingService` across `BsonDocument` and `BsonArray` fields before serializing to the LLM.
* **Secret Management:** Store `AI:ApiKey`, `Security:PiiHashKey`, and `OAuth:ClientSecret` in **Azure Key Vault** using Managed Identity.