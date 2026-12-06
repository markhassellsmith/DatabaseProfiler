# Constraint Discovery - UI Presentation Plan

## Overview
I've identified where constraint information will be presented to users. This plan outlines the UI integration strategy for displaying discovered constraints from all 6 database providers.

---

## UI Presentation Strategy

### Primary Location: New "Constraints" Page (Like Relationships)

**Path**: `/Constraints` (new Razor page)
**Pattern**: Mirrors the existing `/Relationships` page structure

The Relationships page is the perfect template because:
- ✅ Already handles database-specific constraint discovery
- ✅ Has summary statistics, filtering, search, and export
- ✅ Supports multiple database providers
- ✅ Has badge-based status indicators

**New Page Structure:**
```
DatabaseProfiler.App\Pages\Constraints\
  ├── Index.cshtml          (UI template)
  └── Index.cshtml.cs       (page model)
```

---

## UI Layout Design

### 1. Summary Section (Top)
Similar to Relationships page, showing constraint statistics:

```
╔════════════════════════════════════════════════════════════════════════╗
║ Constraints Summary                                                     ║
├─────────────────────────────────────────────────────────────────────────┤
║ Total Constraints: 247                                                  ║
║                                                                         ║
║ [Primary Keys: 42]  [Foreign Keys: 85]  [Unique: 34]                   ║
║ [Check: 56]  [Not Null: 30]                                            ║
║                                                                         ║
║ ⚠ Disabled: 3  |  ⚠ Unvalidated: 2                                      ║
╚════════════════════════════════════════════════════════════════════════╝
```

**Elements:**
- Total constraint count
- Badges by constraint type with counts
- Warning indicators for disabled/unvalidated constraints
- Export to Excel button (top-right)

### 2. Filtering & Search Section (Middle)
```
╔════════════════════════════════════════════════════════════════════════╗
║ Search by Table Name: [_________________]                              ║
║                                                                         ║
║ Filter by Type: [All ▼]                                                 ║
║ Show: [✓ Enabled]  [✓ Disabled]  [✓ All]                               ║
╚════════════════════════════════════════════════════════════════════════╝
```

**Features:**
- Full-text search by table or constraint name
- Dropdown filter by constraint type (PK, FK, UNIQUE, CHECK, NOT NULL)
- Checkboxes to toggle enabled/disabled constraints

### 3. Constraints Grid (Main Content)
```
╔═══════════════════════════════════════════════════════════════════════════════════════════════╗
║ Constraint Name  │ Type        │ Table                │ Columns     │ Details      │ Status    ║
├─────────────────────────────────────────────────────────────────────────────────────────────────┤
║ PK_CUSTOMERS     │ PRIMARY KEY │ SALES.CUSTOMERS      │ ID          │              │ ✓ ENABLED ║
║ FK_ORDERS_CUST   │ FOREIGN KEY │ SALES.ORDERS         │ CUSTOMER_ID │ → CUSTOMERS  │ ✓ ENABLED ║
║ UQ_EMAIL         │ UNIQUE      │ USERS.ACCOUNTS       │ EMAIL       │              │ ✓ ENABLED ║
║ CK_AGE_RANGE     │ CHECK       │ HR.EMPLOYEES         │ N/A         │ AGE >= 18    │ ✓ ENABLED ║
║ NN_NAME          │ NOT NULL    │ PRODUCTS.ITEMS       │ PRODUCT_NAME│              │ ✓ ENABLED ║
║ FK_LINES_ORD     │ FOREIGN KEY │ SALES.ORDER_LINES    │ ORDER_ID    │ → ORDERS     │ 🔴 DISABLED
║ CK_PRICE         │ CHECK       │ PRODUCTS.ITEMS       │ N/A         │ UNIT_PRICE > 0 │ ⚠ UNVAL'd
╚═══════════════════════════════════════════════════════════════════════════════════════════════╝
```

**Columns:**
1. **Constraint Name** - Clickable to show details modal
2. **Type** - Color-coded badge (PK=blue, FK=green, UNIQUE=yellow, CHECK=orange, NOT NULL=gray)
3. **Table** - Fully qualified table name
4. **Columns** - Comma-separated for multi-column constraints
5. **Details** - Shows:
   - FK: "→ ReferencedTable(columns)"
   - CHECK: Preview of condition (truncated if long)
   - Others: Empty or status
6. **Status** - Icons:
   - ✓ ENABLED - Green check
   - 🔴 DISABLED - Red X
   - ⚠ UNVALIDATED - Yellow warning (FK-only)

---

## Secondary Locations (Enhanced)

### 1. Schema Object Browser
Add "Constraints" tab alongside existing tabs (Tables, Views, Procedures)

**Current**: Tables | Views | Functions | Stored Procedures | Packages
**Enhanced**: Tables | Views | Functions | Stored Procedures | Packages | **Constraints**

When selected, shows constraints grouped by table:
```
├─ CUSTOMERS (3 constraints)
│  ├─ PK_CUSTOMERS [PRIMARY KEY]
│  ├─ UQ_EMAIL [UNIQUE]
│  └─ CK_RATING [CHECK: RATING BETWEEN 1 AND 5]
├─ ORDERS (4 constraints)
│  ├─ PK_ORDERS [PRIMARY KEY]
│  ├─ FK_ORDERS_CUST [FOREIGN KEY → CUSTOMERS]
│  ├─ CK_ORDER_DATE [CHECK]
│  └─ NN_TOTAL [NOT NULL]
```

### 2. Entity Relationship Diagram (ERD)
Enhance ERD with constraint annotations:
- **FK arrows** already shown
- **UC indicators** - small "U" badge on columns with UNIQUE
- **CHECK indicators** - small "✓" badge on columns with CHECK
- **NOT NULL indicators** - small "⊕" symbol on NOT NULL columns
- **Tooltip on hover** - shows constraint details

### 3. Column Browser
Add "Constraints" column to column details:
```
Column Name  │ Type      │ Nullable │ Constraints
─────────────┼───────────┼──────────┼──────────────────────────
ID           │ NUMBER    │ No       │ PK_CUSTOMERS (PK)
EMAIL        │ VARCHAR   │ No       │ UQ_EMAIL (UNIQUE)
CUSTOMER_ID  │ NUMBER    │ No       │ FK_ORDERS_CUST (FK)
									│ CK_FK_VALID (CHECK)
RATING       │ NUMBER    │ Yes      │ CK_RATING (CHECK)
```

### 4. Reports
Add "Constraints Report" export alongside Table/Relationship reports:
- Excel sheet with constraint summary
- Sheet per constraint type
- Sheet with constraint coverage analysis

---

## Feature Details

### Constraint Details Modal
Clicking a constraint name opens detailed view:

```
╔═════════════════════════════════════════════════════════════╗
║ Constraint Details: PK_CUSTOMERS                           ║
├─────────────────────────────────────────────────────────────┤
║ Type:          PRIMARY KEY                                  ║
║ Schema:        SALES                                        ║
║ Table:         CUSTOMERS                                   ║
║ Columns:       ID                                           ║
║ Status:        ENABLED ✓                                    ║
║ Validated:     Yes                                          ║
║                                                             ║
║ Created:       2024-01-15 14:30:22                          ║
║ Last Modified: 2024-11-20 09:15:00                          ║
╠═════════════════════════════════════════════════════════════╣
║ [Copy SQL] [Copy Name] [Close]                              ║
╚═════════════════════════════════════════════════════════════╝
```

For FK constraints:
```
║ Referenced Schema:  SALES                                   ║
║ Referenced Table:   ORDERS                                  ║
║ Referenced Columns: CUSTOMER_ID                             ║
║ Delete Action:      CASCADE                                 ║
║ Update Action:      RESTRICT                                ║
```

For CHECK constraints:
```
║ Condition: AGE >= 18 AND AGE <= 65 AND DEPARTMENT IN ...   ║
║ [Copy Condition]                                            ║
```

### Export to Excel
Similar to Relationships export:
- Sheet 1: Constraint Summary (statistics)
- Sheet 2: All Constraints (detailed grid)
- Sheet 3: Primary Keys (filtered)
- Sheet 4: Foreign Keys (filtered)
- Sheet 5: Unique Constraints (filtered)
- Sheet 6: Check Constraints (filtered)
- Sheet 7: Not Null Constraints (filtered)
- Sheet 8: Constraint Analysis (coverage, disabled, unvalidated)

---

## Implementation Architecture

### New Files to Create

**UI/Pages:**
```
DatabaseProfiler.App\Pages\Constraints\
  ├── Index.cshtml       (Razor template - ~300 lines, mirrors Relationships)
  └── Index.cshtml.cs    (Page model - ~200 lines)
```

**Services (Already created):**
- OracleConstraintDiscovery.cs ✅ (exists)
- SqlServerConstraintDiscovery.cs (to create)
- PostgreSqlConstraintDiscovery.cs (to create)
- MySqlConstraintDiscovery.cs (to create)
- Db2ConstraintDiscovery.cs (to create)
- MicrosoftAccessConstraintDiscovery.cs (to create)

**Models (Already created):**
- ConstraintModel.cs ✅ (exists)
- ConstraintBrowserViewModel.cs ✅ (exists)

**Services (Extensions):**
- SchemaDiscoveryService.cs - Add `DiscoverConstraintsAsync()` method
- ConstraintReportService.cs - Create new for Excel export (similar to RelationshipReportService)

**Interface:**
- IDatabaseMetadataProvider.cs - Add `DiscoverConstraintsAsync()` method signature (optional, or just implement in providers)

### Database Feature Flag
Update DatabaseProviderCapabilities to add:
```csharp
public enum DatabaseFeature
{
	// ... existing ...
	Constraints  // NEW
}

// Update Supports() switch to include Constraints for all 6 providers:
DatabaseProfiler.SqlServer => ... or DatabaseFeature.Constraints,
DatabaseProfiler.PostgreSql => ... or DatabaseFeature.Constraints,
DatabaseProfiler.Oracle => ... or DatabaseFeature.Constraints,
DatabaseProfiler.MySql => ... or DatabaseFeature.Constraints,
DatabaseProfiler.Db2 => ... or DatabaseFeature.Constraints,
DatabaseProfiler.MicrosoftAccess => ... or DatabaseFeature.Constraints,
```

---

## Navigation Integration

### Main Menu
Add link in navigation:
```
Schema Discovery
  ├─ Databases
  ├─ Tables & Columns
  ├─ Objects
  ├─ Relationships
  └─ Constraints  ← NEW
```

### Database Connections Page
Add "Browse Constraints" button/link (like existing "Browse Relationships")

---

## Workflow

**User Flow:**
1. User connects to database
2. User navigates to Constraints page
3. Constraint discovery runs (async, with progress)
4. Results displayed with statistics and grid
5. User can:
   - Search/filter constraints
   - View constraint details
   - Export to Excel
   - Click to view in ERD or column browser

---

## Implementation Sequence

### Phase 1: Core Infrastructure (This Task)
- [x] Create Constraint models (ConstraintModel, ConstraintBrowserViewModel)
- [x] Implement OracleConstraintDiscovery
- [ ] Implement constraint discovery for SQL Server, PostgreSQL, MySQL, Db2, MicrosoftAccess
- [ ] Update DatabaseProviderCapabilities with Constraints feature flag
- [ ] Add DiscoverConstraintsAsync() to all provider implementations

### Phase 2: UI/Pages (Next Sprint)
- [ ] Create Constraints/Index.cshtml (Razor template)
- [ ] Create Constraints/Index.cshtml.cs (page model)
- [ ] Implement ConstraintReportService for Excel export
- [ ] Add navigation links and UI integration

### Phase 3: Enhanced Features (Future Sprint)
- [ ] Add Constraints tab to Schema Object Browser
- [ ] Enhance ERD with constraint indicators
- [ ] Add Constraints column to Column Browser
- [ ] Create Constraint Analysis report

---

## Technical Benefits

✅ **Consistency** - Follows existing Relationships page pattern
✅ **Scalability** - Works across all 6 database providers
✅ **Discoverability** - Central location for constraint information
✅ **Actionability** - Export, search, filter capabilities
✅ **Maintenance** - Leverages existing UI patterns and services
✅ **User Value** - Comprehensive constraint visibility across all databases

---

## Success Criteria

- [ ] Constraints page displays discovered constraints
- [ ] All 6 database providers supported
- [ ] Grid displays 500+ constraints without lag
- [ ] Search/filter works efficiently
- [ ] Excel export completes within 5 seconds
- [ ] All constraint types properly categorized
- [ ] Status indicators (enabled/disabled/unvalidated) working
- [ ] Mobile-responsive design maintained
- [ ] No regressions to existing pages

---

## Summary

**Presentation Location:**
- **Primary**: New `/Constraints` page (Razor pages, mirrors `/Relationships`)
- **Secondary**: Schema Object Browser tabs, ERD annotations, Column details, Reports

**User Experience:**
- Summary statistics by constraint type
- Searchable/filterable grid
- Detailed constraint information on demand
- Excel export for reporting
- Status indicators for problem constraints

**Implementation Timeline:**
- Phase 1 (This task): Discovery services for all 6 providers
- Phase 2 (Next sprint): UI pages and basic display
- Phase 3 (Future): Enhanced features (ERD, column browser, analysis)
