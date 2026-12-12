using EventFlow.Api.Auth;
using EventFlow.Api.Configuration;
using EventFlow.Api.Endpoints.Contracts;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Infrastructure.Budgeting;

namespace EventFlow.Api.Endpoints;

/// <summary>
/// Budgets (/events/{eventId}/budget), budget items, resource-cost suggestions, the rule evaluation, expenses
/// (/events/{eventId}/expenses) and budget rules (/budget-rules).
/// </summary>
internal static class BudgetEndpoints
{
    private static readonly string ReadBudget = PermissionPolicies.AnyOf(
        Permissions.Budgets.ManageOwn, Permissions.Budgets.ReadAny, Permissions.Budgets.ManageAny);
    private static readonly string ManageBudget = PermissionPolicies.AnyOf(Permissions.Budgets.ManageOwn, Permissions.Budgets.ManageAny);
    private static readonly string ReadRules = PermissionPolicies.AnyOf(Permissions.BudgetRules.Manage, Permissions.Budgets.ReadAny);

    public static IEndpointRouteBuilder MapBudgetEndpoints(this IEndpointRouteBuilder app)
    {
        MapBudget(app);
        MapItems(app);
        MapExpenses(app);
        MapRules(app);
        return app;
    }

    private static void MapBudget(IEndpointRouteBuilder app)
    {
        var budget = app.MapV1("/events/{eventId:guid}/budget").WithTags("Budgets");

        budget.MapGet("/", async (Guid eventId, HttpContext http, BudgetService service, CancellationToken ct) =>
            {
                var result = await service.GetAsync(eventId, ct);
                EntityTags.Set(http, result.Version);
                return TypedResults.Ok(result);
            })
            .RequireAuthorization(ReadBudget)
            .WithName("GetBudget")
            .WithSummary("The budget with its active items, planned/actual/variance per category and overall, the latest 20 expenses and the rule evaluation run now (the organizer with budgets.manage_own, budgets.read_any or budgets.manage_any). The ETag header is the version for If-Match.")
            .Produces<BudgetResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        budget.MapPost("/", async (Guid eventId, BudgetInput input, HttpContext http, BudgetService service, CancellationToken ct) =>
            {
                var created = await service.CreateAsync(eventId, input.Limit, ct);
                EntityTags.Set(http, created.Version);
                return TypedResults.Created($"/api/v1/events/{eventId}/budget", created);
            })
            .RequireAuthorization(ManageBudget)
            .Validate<BudgetInput>()
            .WithName("CreateBudget")
            .WithSummary("Creates the event's budget in the platform currency (one per event: 409 budget-exists). 409 not-editable while the event is under review, approved or closed.")
            .Produces<BudgetResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        budget.MapPut("/", async (Guid eventId, BudgetInput input, HttpContext http, BudgetService service, CancellationToken ct) =>
            {
                var updated = await service.UpdateLimitAsync(eventId, input.Limit, EntityTags.Required(http.Request), ct);
                EntityTags.Set(http, updated.Version);
                return TypedResults.Ok(updated);
            })
            .RequireAuthorization(ManageBudget)
            .Validate<BudgetInput>()
            .WithMetadata(RequiredHeaderMetadata.IfMatch)
            .WithName("UpdateBudget")
            .WithSummary("Changes the total limit. Needs If-Match (428/412). 409 budget-locked once scheduled; 409 not-editable while under review, approved or closed.")
            .Produces<BudgetResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired);

        budget.MapGet("/evaluation", async (Guid eventId, BudgetService service, CancellationToken ct) =>
                TypedResults.Ok(await service.EvaluateAsync(eventId, ct)))
            .RequireAuthorization(ReadBudget)
            .WithName("EvaluateBudget")
            .WithSummary("Runs the active budget rules now against the budget's active items: each rule's result, message and details.")
            .Produces<BudgetEvaluationResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        budget.MapGet("/suggestions", async (Guid eventId, BudgetService service, CancellationToken ct) =>
                TypedResults.Ok(await service.SuggestionsAsync(eventId, ct)))
            .RequireAuthorization(ReadBudget)
            .WithName("GetBudgetSuggestions")
            .WithSummary("Suggested lines from the event's active venue reservation (its price) and active allocations (the item's current daily rate × quantity × days), each with its key and the line created when it was last accepted.")
            .Produces<BudgetSuggestionsResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        budget.MapPost("/suggestions/accept", async (Guid eventId, AcceptSuggestionsRequest request, HttpContext http, BudgetService service,
                CancellationToken ct) =>
            {
                var result = await service.AcceptSuggestionsAsync(eventId, request.Keys, ct);
                EntityTags.Set(http, result.Version);
                return TypedResults.Ok(result);
            })
            .RequireAuthorization(ManageBudget)
            .Validate<AcceptSuggestionsRequest>()
            .WithName("AcceptBudgetSuggestions")
            .WithSummary("Creates Manual items from the given suggestion keys with the unit cost as it is now (a snapshot). A key accepted before updates its line. 400 for unknown keys; 409 budget-locked or not-editable.")
            .Produces<BudgetResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static void MapItems(IEndpointRouteBuilder app)
    {
        var items = app.MapV1("/events/{eventId:guid}/budget/items").WithTags("Budgets");

        items.MapPost("/", async (Guid eventId, BudgetItemInput input, HttpContext http, BudgetService service, CancellationToken ct) =>
            {
                var created = await service.AddItemAsync(eventId, input.ToCommand(), ct);
                EntityTags.Set(http, created.Version);
                return TypedResults.Created($"/api/v1/events/{eventId}/budget/items/{created.Id}", created);
            })
            .RequireAuthorization(ManageBudget)
            .Validate<BudgetItemInput>()
            .WithName("AddBudgetItem")
            .WithSummary("Adds a line; amount = round(quantity × unitCost, 2), half away from zero. 409 budget-locked once scheduled; 409 not-editable while under review, approved or closed.")
            .Produces<BudgetItemResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        items.MapPut("/{itemId:guid}", async (Guid eventId, Guid itemId, BudgetItemInput input, HttpContext http, BudgetService service,
                CancellationToken ct) =>
            {
                var updated = await service.UpdateItemAsync(eventId, itemId, input.ToCommand(), EntityTags.Required(http.Request), ct);
                EntityTags.Set(http, updated.Version);
                return TypedResults.Ok(updated);
            })
            .RequireAuthorization(ManageBudget)
            .Validate<BudgetItemInput>()
            .WithMetadata(RequiredHeaderMetadata.IfMatch)
            .WithName("UpdateBudgetItem")
            .WithSummary("Replaces a line (the amount is recomputed). Needs If-Match with the item's version (428/412). 409 budget-locked or not-editable.")
            .Produces<BudgetItemResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired);

        items.MapDelete("/{itemId:guid}", async (Guid eventId, Guid itemId, HttpContext http, BudgetService service, CancellationToken ct) =>
            {
                await service.RemoveItemAsync(eventId, itemId, EntityTags.Optional(http.Request), ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(ManageBudget)
            .WithName("RemoveBudgetItem")
            .WithSummary("Removes a line from a Draft budget: it is kept for the record (removed_at/by, audited) but no longer counts. 409 budget-locked once scheduled; 409 not-editable while under review, approved or closed. If-Match is optional.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
    }

    private static void MapExpenses(IEndpointRouteBuilder app)
    {
        var expenses = app.MapV1("/events/{eventId:guid}/expenses").WithTags("Budgets");

        expenses.MapPost("/", async (Guid eventId, ExpenseInput input, BudgetService service, CancellationToken ct) =>
            {
                var created = await service.RecordExpenseAsync(eventId, input.ToCommand(), ct);
                return TypedResults.Created($"/api/v1/events/{eventId}/expenses", created);
            })
            .RequireAuthorization(ManageBudget)
            .Validate<ExpenseInput>()
            .RequireIdempotencyKey<ExpenseInput>()
            .WithName("RecordExpense")
            .WithSummary("Records an actual cost in the budget's currency, optionally linked to a budget line; audited. Needs Idempotency-Key. Allowed once the event is Scheduled, Published or Completed (409 expenses-not-allowed), also when the budget is locked. Receipts come with file uploads later.")
            .Produces<ExpenseResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        expenses.MapGet("/", async (Guid eventId, int? page, int? pageSize, BudgetService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ListExpensesAsync(eventId, QueryParams.Page(page, pageSize), ct)))
            .RequireAuthorization(ReadBudget)
            .WithName("ListExpenses")
            .WithSummary("The budget's expenses, latest first, with the category of the linked line.")
            .Produces<PagedResponse<ExpenseResponse>>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static void MapRules(IEndpointRouteBuilder app)
    {
        var rules = app.MapV1("/budget-rules").WithTags("Budget rules");

        rules.MapGet("/", async (BudgetRuleService service, CancellationToken ct) => TypedResults.Ok(await service.ListAsync(ct)))
            .RequireAuthorization(ReadRules)
            .WithName("ListBudgetRules")
            .WithSummary("Every budget rule, active and inactive, by code (budget_rules.manage or budgets.read_any).")
            .Produces<IReadOnlyList<BudgetRuleResponse>>();

        rules.MapGet("/{id:guid}", async (Guid id, HttpContext http, BudgetRuleService service, CancellationToken ct) =>
            {
                var rule = await service.GetAsync(id, ct);
                EntityTags.Set(http, rule.Version);
                return TypedResults.Ok(rule);
            })
            .RequireAuthorization(ReadRules)
            .WithName("GetBudgetRule")
            .WithSummary("A budget rule. The ETag header is the version for If-Match.")
            .Produces<BudgetRuleResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        rules.MapPost("/", async (BudgetRuleCreateInput input, HttpContext http, BudgetRuleService service, CancellationToken ct) =>
            {
                var created = await service.CreateAsync(input.Code, input.ToCommand(), ct);
                EntityTags.Set(http, created.Version);
                return TypedResults.Created($"/api/v1/budget-rules/{created.Id}", created);
            })
            .RequireAuthorization(Permissions.BudgetRules.Manage)
            .Validate<BudgetRuleCreateInput>()
            .WithName("CreateBudgetRule")
            .WithSummary("Adds a rule. Parameters are checked for the rule type (422 invalid-rule-parameters with field errors); 409 duplicate-code.")
            .Produces<BudgetRuleResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        rules.MapPut("/{id:guid}", async (Guid id, BudgetRuleUpdateInput input, HttpContext http, BudgetRuleService service, CancellationToken ct) =>
            {
                var updated = await service.UpdateAsync(id, input.ToCommand(), EntityTags.Optional(http.Request), ct);
                EntityTags.Set(http, updated.Version);
                return TypedResults.Ok(updated);
            })
            .RequireAuthorization(Permissions.BudgetRules.Manage)
            .Validate<BudgetRuleUpdateInput>()
            .WithName("UpdateBudgetRule")
            .WithSummary("Changes a rule's name, type, parameters, severity or isActive (rules are deactivated, never deleted). 422 invalid-rule-parameters. If-Match is optional (412 if stale).")
            .Produces<BudgetRuleResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    }
}
