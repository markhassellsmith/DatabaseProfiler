All values selected in pages that are needing to be shared will be stored in session variables to allow inter-page communication.

A schema selection control will be available on multiple pages, but the selected value set
(a string of comma separated values) will be stored in a session variable.
I'm not sure what type of control, but it needs to allow all, some or none to be selected.  
Consider making this a modular "component" that can be inserted into multiple pages,  if that is a correct term in .cshtml markup.
When the selected schema values are needed for queries, the session variable will be parsed into individual items.
The schema selection control will need a button on some pages, because it acts as a filter and it might need to trigger a postback.
Perhaps on other pages it will not need the button, so that could be hidden in those situations.
Not completely sure about this design, but read below for the use scenarios.

Consider whether the following enumerated special schema items are needed:
	A generic schema value "All Schemas" could be assigned to mean all.  That appears now on the breadcrumb.
	A generic schema value "No Schemas" could be assigned to mean none in the case of Access.
	On the breadcrumb, do we want to actually list the comma-separated values when the schema selection is "All Schemas", or not.
	I think my answer is no on the breadcrumb, because the user can look at one of the instances
	of the schema selection control to see what the values are in the case of "All Schemas".
	You decide if you think something should be changed from this.

Workflow:

User starts on Home Page and is directed to navigate to the Connection page.

The breadcrumbs will display the selected values as currently designed, but must be updated when any value changes.

On the visit to the Connection page, the user either enters manually enters details to save and connect, or chooses an existing connection to connect.
If the connection is not successful, the user remains on the Connection page.
If the connection is successful, the user is navigated to the Databases page.
The connection success is saved in a session variable and helps determine the available menu options.

Then on the first visit to the Databases page, the user only sees the selection UI for databases, with none selected. 
The user makes a choice on a database value. 
Once this is selected, the Databases page posts back and then displays a schema selection control(s) below the database selection dropdown
So we have a pair of dependent controls for database and schema on this page.
The user makes selection(s) for schema, the value of which is a comma separated list (except for Access, where this control is hidden and the schema selection action is bypassed).
Once the value or values are selected, the user will be able to click on the View Objects button.

At this point the selected values include Provider, Server, Database, and Schema/Owner(s).

So the Object Browser only becomes available when those values above have been selected.

From this point, the top menu now includes Object Browser, Relationships, Constraints, Data Profiling, and Reports, plus the original items Home, Connection, and Databases.

We will assume the user has clicked the aforementioned button and navigates onward to Object Browser.
This page has a control for Schema / Owner (which acts as a filter), and a Search box for object name.
The selected schema(s) from the session variable should be already be visible on the schema control.
And the objects listed should already be filtered by using the schemas that were selected.
But the user can change the schema selection on the Object Browser screen if desired.
On the Object Browser, the list of objects and the counts should be reflective of the schema session value.
If the schema selection is changed, then the list of values and the counts will change.

Assume the user navigates to Relationships.
Currently, the Relationships page is not aware of the selected value of schema, and shows all relationship rows.
This needs to be fixed so the display shows a filtered view with the incoming schema values.
Also, a schema selection control should be added to the screen above the table name search box.
Likewise the display should refilter the summary box, the list of relationships and the counts if the schema selection is changed.

Assume the user navigates to Constraints.
The same comments apply to the Constraints page as made previously about the Relationships page.
Currently, the Constraints page is not aware of the selected value of the schema, and shows all constraints.
This needs to be fixed so the display shows a filtered view with the incoming schema values.
Also, a schema selection control should be added to the screen above the table name search box.
Likewise the display should refilter the summary box, the list of relationships and the counts if the schema selection is changed.

Assume the user navigates to the Data Profiling page.
This page is a little different than the previous two.
The important user control is the table selection drop-down.
The tables are labeled with the format schema.tablename.
The user only needs to select a single schema.tablename at a time.  
The user can choose to avoid schemas for which he/she is not interested, so a schema selection control is not needed for this page to limit extraneous info.
So we do not need to make changes on this page.

Assume the user navigates to Reports/Tables.
The page currently displays a complete list of tables in all schema.
In some cases, Oracle for example, this list is rather long for system tables.
A schema selection control might be a useful improvement on this page.

Reports/Relationships.
Even though we have asked for a schema control to filter the relationships on the Relationships page, 
	we will accept the output of ALL relationships into Excel on a single tab of a worksheet.
That will not be too much of an inconvenience. No changes needed to the report output.

Reports/Constraints
Even though we have asked for a schema control to filter the constraints on the page, 
	we will accept the output of ALL constraints into Excel on a single tab of a worksheet.
That will not be too much of an inconvenience. No changes needed to the report output.

Reports/ERD
Because all tables, including system tables,  are listed in a grid on this page, a schema selection control 
that acts as a filter would be a useful improvement on this page.

Reports/Script Export (ZIP)
I'm 50/50 deciding abouit this page.   
There are a lot of objects in an Oracle database, so just all or nothing buttons by itself
may not be enough to improve the user experience.
It might be userful to add the schema selection control to act as a filter, helping to weed out some
of the noise of system objects among the choices for scripting.
The schema selection control should be above the grid for selecting objects.
And as always, changing the selected schema(s) should change the list of objects from which to script, and also change the counts.
The  schema control can have a postback button, if that's how you do it to refresh the objects list.

---

## Amendments Based on Latest Decisions

1. Schema selections are stored in session as a canonical CSV string.
2. Canonical string rules:
   - deduplicated
   - sorted alphabetically
   - no spaces between values
3. Use safe token encoding for provider quirks:
   - encode each schema token with URL encoding before joining by comma
   - decode each token after split when reading from session
4. Schema changes are applied by clicking an Apply button in the schema control.
5. Breadcrumb behavior:
   - show "All Schemas" when full set is selected
   - show canonical CSV for a subset
6. Access behavior:
   - fixed schema value: "No Schemas"
   - no schema selection control
   - no schema filter effect (null/no-op filter)
7. Some report pages intentionally do not use schema filtering based on workflow simplicity and report intent.
8. Every Excel export uses one shared file-name convention:
   - `ServerOrHost_Database_ReportKind_YYYYMMDD_HHmmss.xlsx`
   - SQL Server host/instance and host/port separators are normalized to hyphens.
   - Microsoft Access uses the friendly file name as the source segment and omits the `.mdb`/`.accdb` extension.
   - Report kinds use `DatabaseReport`, `TableReport`, `Relationships`, or `Constraints`.
   - UTC timestamps use invariant `yyyyMMdd_HHmmss` formatting.
9. Provider-native SQL is mandatory:
   - SQL Server discovery and reports must use SQL Server/T-SQL catalog syntax and functions.
   - Oracle discovery and reports must use Oracle catalog views and PL/SQL/DBMS_METADATA behavior.
   - PostgreSQL discovery and reports must use PostgreSQL information_schema/pg_catalog syntax.
   - MySQL discovery and reports must use MySQL catalog syntax.
   - DB2 discovery and reports must use DB2 catalog syntax.
   - Microsoft Access discovery and exports must use Microsoft Access/OLE DB/DAO behavior.
   - Provider-specific SQL must remain in that provider's implementation; it must not be shared as generic SQL for every provider.

---

## Implementation Task Checklist

### Phase 0 - Design Lock (must complete before code)
- [ ] Define canonical schema comparer and ordering behavior (OrdinalIgnoreCase unless repository standard differs)
- [ ] Confirm full-set detection rule used to show "All Schemas"
- [ ] Confirm exact breadcrumb display format for subset CSV (length limits / truncation policy if needed)
- [ ] Confirm Access "No Schemas" handling in session and breadcrumb

### Phase 1 - Shared Infrastructure
- [x] Add shared helper/service for schema set canonicalization and encoding/decoding
- [x] Add helper methods:
  - [x] Parse session schema CSV -> schema list
  - [x] Normalize schema list -> canonical sorted unique list
  - [x] Serialize canonical list -> encoded CSV
  - [x] Compare selected set with available set (for "All Schemas" detection)
- [x] Add/adjust session extension methods to use the helper consistently
- [x] Add unit tests for helper/service:
  - [x] casing differences
  - [x] duplicates
  - [x] unicode
  - [x] commas/special chars in schema names
  - [x] empty and null behavior

### Phase 2 - Reusable Schema Selection Component
- [x] Create reusable schema selection UI component/partial for Razor pages
- [x] Component features:
  - [x] checkbox list
  - [x] Select All / Clear All
  - [x] Apply button (single postback)
  - [x] optional hide/show Apply button via parameter
  - [x] optional read-only mode if needed
- [x] Ensure component accepts:
  - [x] available schema list
  - [x] selected schema list
  - [x] form field name(s)
  - [x] provider capabilities (schema-aware or not)
- [x] Add component-level validation/guardrails (empty selection allowed where required)

### Phase 3 - Breadcrumb and Global Context
- [x] Update breadcrumb view model mapping for multi-schema session value
- [x] Implement display rules:
  - [x] full set => "All Schemas" (stored using the null sentinel)
  - [x] subset => decoded canonical CSV
  - [x] Access => "No Schemas"
- [x] Verify breadcrumb mapping updates after schema apply; page-level visual verification is in Phase 6

### Phase 4 - Page Integration (by workflow priority)

#### 4A. Databases page
- [x] Add dependent schema selection control after database selection
- [x] Persist schema set to session using canonical encoded CSV
- [x] Gate "View Objects" and dependent navigation until schema scope is initialized

#### 4B. Object Browser
- [x] Initialize schema control from session value
- [x] Apply filter to all object lists and counts
- [x] Persist schema changes back to session via Apply

#### 4C. Relationships page
- [x] Add schema control above search
- [x] Filter summary boxes, relationship grid, and counts by selected schema set
- [x] Persist schema changes and refresh results via Apply
- [x] Keep report export unfiltered per workflow

#### 4D. Constraints page
- [x] Add schema control above search
- [x] Filter summary boxes, constraints grid, and counts by selected schema set
- [x] Persist schema changes and refresh results via Apply
- [x] Keep report export unfiltered per workflow

#### 4E. Reports/Tables (optional improvement)
- [x] Add schema control
- [x] Filter available table list and counts
- [x] Keep report generation behavior consistent with selected table workflow

#### 4F. Reports/ERD (recommended)
- [x] Add schema control
- [x] Filter table grid and counts using selected schema set

#### 4G. Reports/Script Export (decision-dependent)
- [x] Add schema control above object grid
- [x] Filter selectable objects and displayed counts
- [x] Ensure zip generation uses selected object values reliably after filtering

### Phase 5 - Explicit Non-Changes (per workflow)
- [x] Keep Data Profiling page unchanged (table dropdown is sufficient)
- [x] Keep Reports/Relationships export output as all relationships
- [x] Keep Reports/Constraints export output as all constraints

### Phase 6 - Validation Matrix
- [ ] Provider-native SQL audit:
  - [ ] Verify every SQL text is in the implementation for the matching provider
  - [ ] Reject SQL Server-only functions from Oracle/PostgreSQL/MySQL/DB2/Access implementations
  - [ ] Reject Oracle-only functions from SQL Server/PostgreSQL/MySQL/DB2/Access implementations
  - [ ] Reject PostgreSQL/MySQL/DB2/Access-only APIs from other provider implementations
  - [ ] Verify provider-specific catalog names, aggregate syntax, pagination, quoting, and data-type mappings
- [ ] Provider coverage:
  - [ ] SQL Server
  - [ ] Oracle
  - [ ] PostgreSQL
  - [ ] MySQL
  - [ ] IBM Db2
  - [ ] Access
- [ ] Verify schema filtering behavior:
  - [ ] all selected
  - [ ] subset selected
  - [ ] none selected (where allowed)
- [ ] Verify breadcrumb consistency across navigation
- [ ] Verify session persistence after navigation and page refresh
- [ ] Verify counts always match filtered lists

### Phase 7 - Documentation and Rollout
- [ ] Update user documentation/help text for schema workflow
- [ ] Add short developer note on canonical schema encoding format
- [ ] Add migration note (single-schema to multi-schema session interpretation)
- [ ] Implement in small PR batches by phase/page group to reduce regression risk

---

## Suggested Execution Order

1. Phase 0 + Phase 1 (shared rules first)
2. Phase 2 + Phase 3 (component + breadcrumb)
3. Phase 4B (Object Browser) as first real integration test
4. Phase 4C + 4D (Relationships/Constraints)
5. Phase 4E + 4F + optional 4G (reports)
6. Phase 6 + Phase 7 stabilization
