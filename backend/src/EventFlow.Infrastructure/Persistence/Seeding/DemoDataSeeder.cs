using System.Security.Cryptography;
using EventFlow.Domain.Access;
using EventFlow.Domain.Ai;
using EventFlow.Domain.Approvals;
using EventFlow.Domain.Attendance;
using EventFlow.Domain.Budgeting;
using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.Domain.Inventory;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Persistence.Seeding;

/// <summary>
/// Development-only demo data (docs/DATABASE_DESIGN.md §7.2). Everything is visibly marked as demo data:
/// e-mails use the reserved <c>.test</c> TLD; slugs and SKUs start with <c>demo-</c>; proposals carry
/// <c>"source":"demo-seed"</c> because no AI service produced them. Rows are matched by natural key and
/// an event's whole graph is only created when its slug is missing, so re-running adds nothing.
/// All amounts are in LKR (decision Q1).
/// </summary>
internal sealed class DemoDataSeeder(EventFlowDbContext db, TimeProvider timeProvider)
{
    public const string Prefix = "demo-";
    public const string EmailDomain = "eventflow.test";
    private const string Currency = "LKR";
    private const string TimeZone = "Asia/Colombo";
    private const string DemoPayload = """{"source":"demo-seed","note":"Example proposal created by the demo seed. No AI service was called."}""";
    private static readonly TimeSpan LocalTenAm = TimeSpan.FromHours(4.5); // 10:00 in Asia/Colombo (UTC+05:30)

    private sealed record DemoUser(string Key, string FirstName, string LastName, string Role);

    private sealed record DemoVenue(
        string Slug, string Name, string City, string Region, int Capacity, decimal HourlyRate, decimal? DailyRate, string[] Features);

    private sealed record DemoEquipment(string Category, string Slug, string Name, bool Serialized, int Quantity, decimal DailyRate, string Unit = "unit");

    private sealed record DemoEvent(
        string Slug, string Title, string Category, EventStatus Status, int? StartInDays, int Hours,
        int Attendance, decimal BudgetLimit, string? Venue);

    private static readonly DemoUser[] Users =
    [
        new("attendee", "Amaya", "Perera", ReferenceData.Roles.Attendee),
        new("attendee2", "Kasun", "Fernando", ReferenceData.Roles.Attendee),
        new("attendee3", "Nimali", "Silva", ReferenceData.Roles.Attendee),
        new("organizer", "Dilan", "Jayasinghe", ReferenceData.Roles.EventOrganizer),
        new("venues", "Ruwan", "Wickramasinghe", ReferenceData.Roles.VenueManager),
        new("resources", "Tharushi", "Bandara", ReferenceData.Roles.ResourceManager),
        new("approver", "Sanjeewa", "Gunawardena", ReferenceData.Roles.EventApprover),
        new("approver2", "Ishara", "Rathnayake", ReferenceData.Roles.EventApprover),
        new("admin", "Demo", "Administrator", ReferenceData.Roles.SystemAdministrator),
    ];

    private static readonly DemoVenue[] Venues =
    [
        new("demo-colombo-grand-hall", "Colombo Grand Hall (demo)", "Colombo", "Western", 2000, 150_000m, 1_000_000m,
            ["PROJECTOR", "PA_SYSTEM", "WIFI", "WHEELCHAIR_ACCESS", "PARKING", "STAGE", "AIR_CONDITIONING", "CATERING_KITCHEN", "LIVE_STREAMING"]),
        new("demo-kandy-lakeside-pavilion", "Kandy Lakeside Pavilion (demo)", "Kandy", "Central", 400, 45_000m, 300_000m,
            ["PA_SYSTEM", "WIFI", "PARKING", "STAGE", "OUTDOOR_AREA"]),
        new("demo-galle-fort-courtyard", "Galle Fort Courtyard (demo)", "Galle", "Southern", 250, 35_000m, 240_000m,
            ["OUTDOOR_AREA", "PA_SYSTEM", "WHEELCHAIR_ACCESS"]),
        new("demo-negombo-beach-terrace", "Negombo Beach Terrace (demo)", "Negombo", "Western", 150, 25_000m, 170_000m,
            ["OUTDOOR_AREA", "CATERING_KITCHEN", "PARKING", "WIFI"]),
        new("demo-jaffna-civic-auditorium", "Jaffna Civic Auditorium (demo)", "Jaffna", "Northern", 800, 60_000m, 400_000m,
            ["PROJECTOR", "PA_SYSTEM", "STAGE", "AIR_CONDITIONING", "WHEELCHAIR_ACCESS"]),
        new("demo-colombo-innovation-lab", "Colombo Innovation Lab (demo)", "Colombo", "Western", 40, 8_000m, null,
            ["PROJECTOR", "WIFI", "AIR_CONDITIONING", "LIVE_STREAMING"]),
    ];

    /// <summary>The venue that gets a future maintenance block.</summary>
    private const string BlockedVenue = "demo-kandy-lakeside-pavilion";

    private const string Chairs = "demo-furn-banquet-chair";
    private const string Projector = "demo-vid-fhd-projector";
    private const string MicKit = "demo-aud-wireless-mic-kit";

    private static readonly DemoEquipment[] EquipmentItems =
    [
        // Serialized items: Quantity = number of equipment_units rows.
        new("Audio", MicKit, "Wireless microphone kit", true, 4, 6_000m, "kit"),
        new("Audio", "demo-aud-pa-speaker-pair", "PA speaker pair", true, 2, 18_000m, "pair"),
        new("Audio", "demo-aud-mixer-16ch", "16-channel mixing console", true, 2, 15_000m),
        new("Video & Projection", Projector, "Full HD projector", true, 5, 12_000m),
        new("Video & Projection", "demo-vid-4k-projector", "4K laser projector", true, 2, 35_000m),
        new("Lighting", "demo-lgt-moving-head", "LED moving head light", true, 4, 9_000m),
        new("Staging", "demo-stg-lectern-mic", "Lectern with gooseneck microphone", true, 2, 5_000m),
        new("IT & Networking", "demo-it-wifi-ap", "Wi-Fi access point", true, 5, 3_500m),
        new("IT & Networking", "demo-it-laptop", "Presentation laptop", true, 4, 7_500m),
        new("Signage", "demo-sig-digital-display", "Digital signage display", true, 3, 10_000m),

        // Non-serialized (stock) items.
        new("Audio", "demo-aud-xlr-cable-10m", "XLR cable 10 m", false, 60, 300m, "cable"),
        new("Audio", "demo-aud-mic-stand", "Microphone stand", false, 30, 400m),
        new("Video & Projection", "demo-vid-screen-3m", "Projection screen 3 m", false, 8, 4_000m),
        new("Video & Projection", "demo-vid-hdmi-cable-10m", "HDMI cable 10 m", false, 40, 350m, "cable"),
        new("Lighting", "demo-lgt-led-par", "LED par light", false, 24, 1_500m),
        new("Lighting", "demo-lgt-dmx-cable", "DMX cable", false, 30, 250m, "cable"),
        new("Lighting", "demo-lgt-follow-spot", "Follow spot", false, 4, 8_000m),
        new("Furniture", Chairs, "Banquet chair", false, 600, 150m, "chair"),
        new("Furniture", "demo-furn-round-table", "Round table (10 seats)", false, 60, 1_200m, "table"),
        new("Furniture", "demo-furn-cocktail-table", "Cocktail table", false, 30, 900m, "table"),
        new("Furniture", "demo-furn-registration-desk", "Registration desk", false, 6, 2_000m, "desk"),
        new("Staging", "demo-stg-deck-2x1", "Stage deck 2 m x 1 m", false, 40, 2_500m, "deck"),
        new("Staging", "demo-stg-stairs", "Stage stairs", false, 6, 1_500m),
        new("IT & Networking", "demo-it-switch-24p", "24-port network switch", false, 6, 3_000m),
        new("IT & Networking", "demo-it-ethernet-20m", "Ethernet cable 20 m", false, 50, 200m, "cable"),
        new("Signage", "demo-sig-rollup-banner", "Roll-up banner stand", false, 20, 800m),
        new("Signage", "demo-sig-direction-board", "Directional sign board", false, 30, 500m, "board"),
        new("Power", "demo-pwr-extension-10m", "Extension cord 10 m", false, 80, 200m, "cord"),
        new("Power", "demo-pwr-distribution-box", "Power distribution box", false, 6, 4_500m, "box"),
        new("Power", "demo-pwr-generator-20kva", "Generator 20 kVA", false, 3, 25_000m),
    ];

    /// <summary>One event per status (§7.2), all owned by the demo organizer.</summary>
    private static readonly DemoEvent[] Events =
    [
        new("demo-draft-product-meetup", "Product Meetup (demo)", "meetup", EventStatus.Draft, null, 3, 60, 200_000m, null),
        new("demo-submitted-tech-seminar", "Tech Seminar (demo)", "seminar", EventStatus.Submitted, 45, 6, 150, 500_000m, null),
        new("demo-planning-failed-sports-day", "Corporate Sports Day (demo)", "sports", EventStatus.PlanningFailed, 50, 8, 300, 700_000m, null),
        new("demo-proposal-ready-design-workshop", "Design Workshop (demo)", "workshop", EventStatus.ProposalReady, 55, 4, 80,
            300_000m, "demo-galle-fort-courtyard"),
        new("demo-under-review-annual-conference", "Annual Conference (demo)", "conference", EventStatus.UnderReview, 70, 9, 1200,
            4_000_000m, "demo-colombo-grand-hall"),
        new("demo-changes-requested-trade-expo", "Trade Expo (demo)", "exhibition", EventStatus.ChangesRequested, 80, 8, 600,
            800_000m, "demo-jaffna-civic-auditorium"),
        new("demo-approved-networking-night", "Networking Night (demo)", "networking", EventStatus.Approved, 30, 4, 120,
            600_000m, "demo-negombo-beach-terrace"),
        new("demo-scheduled-training-day", "Staff Training Day (demo)", "training", EventStatus.Scheduled, 21, 7, 35,
            250_000m, "demo-colombo-innovation-lab"),
        new("demo-published-music-evening", "Music Evening (demo)", "concert", EventStatus.Published, 14, 5, 300,
            1_200_000m, "demo-kandy-lakeside-pavilion"),
        new("demo-completed-community-summit", "Community Summit (demo)", "conference", EventStatus.Completed, -20, 8, 500,
            3_000_000m, "demo-colombo-grand-hall"),
    ];

    private static readonly EventStatus[] HappyPath =
    [
        EventStatus.Draft, EventStatus.Submitted, EventStatus.Planning, EventStatus.ProposalReady, EventStatus.UnderReview,
        EventStatus.Approved, EventStatus.Scheduled, EventStatus.Published, EventStatus.Completed,
    ];

    private DateTime _today;
    private DateTime _now;
    private Dictionary<string, Guid> _users = [];
    private Dictionary<string, Guid> _roles = [];

    public async Task<int> SeedAsync(string demoUserPassword, CancellationToken cancellationToken)
    {
        _now = timeProvider.GetUtcNow().UtcDateTime;
        _today = _now.Date;
        _roles = await db.Roles.ToDictionaryAsync(r => r.Name!, r => r.Id, cancellationToken);

        _users = await SeedUsersAsync(demoUserPassword, cancellationToken);
        var venues = await SeedVenuesAsync(cancellationToken);
        var equipment = await SeedEquipmentAsync(cancellationToken);
        await SeedEventsAsync(venues, equipment, cancellationToken);

        var added = db.ChangeTracker.Entries().Count(e => e.State == EntityState.Added);
        await db.SaveChangesAsync(cancellationToken);
        added += await SeedEquipmentDemandAsync(equipment, cancellationToken);
        return added;
    }

    /// <summary>
    /// Extra demand on the demo events' own windows, so that the equipment list of any event on the same day shows real
    /// shortages: serialized items (microphone kits, projectors, PA pairs, 4K projectors) are used up at the peak, stock
    /// items (chairs, banners, tables) nearly so. Each entry is the event's TOTAL for the item: a smaller existing row is
    /// raised to it, a missing row is added, a larger one is left alone, so a second run changes nothing. New rows copy the
    /// status, window and hold of the event's first allocation, so a held event stays held.
    /// </summary>
    private async Task<int> SeedEquipmentDemandAsync(Dictionary<string, Equipment> equipment, CancellationToken cancellationToken)
    {
        (string EventSlug, string Sku, int Total)[] demand =
        [
            ("demo-published-music-evening", MicKit, 4),
            ("demo-published-music-evening", Projector, 5),
            ("demo-published-music-evening", "demo-aud-pa-speaker-pair", 2),
            ("demo-published-music-evening", "demo-vid-4k-projector", 2),
            ("demo-published-music-evening", "demo-sig-rollup-banner", 18),
            ("demo-published-music-evening", "demo-furn-round-table", 55),
            ("demo-scheduled-training-day", "demo-aud-pa-speaker-pair", 1),
            ("demo-scheduled-training-day", "demo-sig-rollup-banner", 6),
            ("demo-approved-networking-night", "demo-furn-cocktail-table", 28),
            ("demo-approved-networking-night", "demo-vid-4k-projector", 1),
        ];

        var slugs = demand.Select(d => d.EventSlug).Distinct().ToList();
        var events = await db.Events.IgnoreQueryFilters().Where(e => slugs.Contains(e.Slug)).ToDictionaryAsync(e => e.Slug, e => e.Id, cancellationToken);
        var ids = events.Values.ToList();
        var held = await db.ResourceAllocations.Where(a => ids.Contains(a.EventId)).ToListAsync(cancellationToken);
        var changed = 0;
        foreach (var (slug, sku, total) in demand)
        {
            if (!events.TryGetValue(slug, out var eventId) || !equipment.TryGetValue(sku, out var item))
            {
                continue;
            }

            var mine = held.Where(a => a.EventId == eventId).ToList();
            var existing = mine.FirstOrDefault(a => a.EquipmentId == item.Id);
            if (existing is not null)
            {
                if (existing.Quantity < total)
                {
                    existing.Quantity = total;
                    changed++;
                }

                continue;
            }

            var template = mine.OrderBy(a => a.CreatedAt).FirstOrDefault();
            if (template is null)
            {
                continue;
            }

            var row = new ResourceAllocation
            {
                EquipmentId = item.Id,
                EventId = eventId,
                Quantity = total,
                During = template.During,
                Status = template.Status,
                HoldExpiresAt = template.HoldExpiresAt,
                ProposalId = template.ProposalId,
                ConfirmedBy = template.ConfirmedBy,
                ConfirmedAt = template.ConfirmedAt,
            };
            db.ResourceAllocations.Add(row);
            held.Add(row);
            changed++;
        }

        await db.SaveChangesAsync(cancellationToken);
        return changed;
    }

    private async Task<Dictionary<string, Guid>> SeedUsersAsync(string password, CancellationToken cancellationToken)
    {
        var emails = Users.Select(u => Email(u.Key).ToUpperInvariant()).ToList();
        var existing = await db.Users.Where(u => emails.Contains(u.NormalizedEmail!))
            .ToDictionaryAsync(u => u.NormalizedEmail!, u => u.Id, cancellationToken);

        var hasher = new PasswordHasher<ApplicationUser>();
        var result = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var demo in Users)
        {
            var email = Email(demo.Key);
            if (existing.TryGetValue(email.ToUpperInvariant(), out var existingId))
            {
                result[demo.Key] = existingId;
                continue;
            }

            var user = new ApplicationUser
            {
                UserName = email,
                NormalizedUserName = email.ToUpperInvariant(),
                Email = email,
                NormalizedEmail = email.ToUpperInvariant(),
                EmailConfirmed = true,
                SecurityStamp = Guid.NewGuid().ToString("N").ToUpperInvariant(),
                ConcurrencyStamp = Guid.NewGuid().ToString(),
            };
            user.PasswordHash = hasher.HashPassword(user, password);

            db.Users.Add(user);
            db.UserRoles.Add(new ApplicationUserRole { UserId = user.Id, RoleId = _roles[demo.Role] });
            db.UserProfiles.Add(new UserProfile
            {
                UserId = user.Id,
                FirstName = demo.FirstName,
                LastName = demo.LastName,
                TimeZone = TimeZone,
            });
            result[demo.Key] = user.Id;
        }

        return result;
    }

    private async Task<Dictionary<string, Venue>> SeedVenuesAsync(CancellationToken cancellationToken)
    {
        var slugs = Venues.Select(v => v.Slug).ToList();
        var venues = await db.Venues.Where(v => slugs.Contains(v.Slug)).ToDictionaryAsync(v => v.Slug, cancellationToken);
        var features = await db.VenueFeatures.ToDictionaryAsync(f => f.Code, f => f.Id, cancellationToken);

        var number = 0;
        foreach (var demo in Venues)
        {
            number++;
            if (venues.ContainsKey(demo.Slug))
            {
                continue;
            }

            var venue = new Venue
            {
                Name = demo.Name,
                Slug = demo.Slug,
                Description = "Demo venue created by the seed. Not a real venue.",
                AddressLine1 = $"{number} Demo Road",
                City = demo.City,
                Region = demo.Region,
                Country = "LK",
                Capacity = demo.Capacity,
                HourlyRate = demo.HourlyRate,
                DailyRate = demo.DailyRate,
                Currency = Currency,
                TimeZone = TimeZone,
                ManagerId = _users["venues"],
            };
            db.Venues.Add(venue);
            venues[demo.Slug] = venue;

            foreach (var code in demo.Features)
            {
                db.VenueFeatureLinks.Add(new VenueFeatureLink { VenueId = venue.Id, FeatureId = features[code] });
            }

            if (demo.Slug == BlockedVenue)
            {
                var start = _today.AddDays(60);
                db.VenueBlocks.Add(new VenueBlock
                {
                    VenueId = venue.Id,
                    During = new TimeWindow(start, start.AddDays(2)),
                    Reason = "Scheduled maintenance (demo)",
                });
            }
        }

        return venues;
    }

    private async Task<Dictionary<string, Equipment>> SeedEquipmentAsync(CancellationToken cancellationToken)
    {
        var skus = EquipmentItems.Select(e => e.Slug).ToList();
        var items = await db.Equipment.Where(e => skus.Contains(e.Sku)).ToDictionaryAsync(e => e.Sku, cancellationToken);
        var categories = await db.EquipmentCategories.ToDictionaryAsync(c => c.Name, c => c.Id, cancellationToken);

        foreach (var demo in EquipmentItems.Where(e => !items.ContainsKey(e.Slug)))
        {
            var item = new Equipment
            {
                CategoryId = categories[demo.Category],
                Name = demo.Name,
                Sku = demo.Slug,
                Description = "Demo equipment item created by the seed.",
                UnitOfMeasure = demo.Unit,
                TotalQuantity = demo.Quantity,
                DailyRate = demo.DailyRate,
                Currency = Currency,
                IsSerialized = demo.Serialized,
            };
            db.Equipment.Add(item);
            items[demo.Slug] = item;

            if (demo.Serialized)
            {
                var prefix = demo.Slug[Prefix.Length..].ToUpperInvariant();
                for (var i = 1; i <= demo.Quantity; i++)
                {
                    db.EquipmentUnits.Add(new EquipmentUnit { EquipmentId = item.Id, SerialNumber = $"DEMO-{prefix}-{i:000}" });
                }
            }
        }

        return items;
    }

    private async Task SeedEventsAsync(
        Dictionary<string, Venue> venues, Dictionary<string, Equipment> equipment, CancellationToken cancellationToken)
    {
        var slugs = Events.Select(e => e.Slug).ToList();
        var existing = await db.Events.IgnoreQueryFilters().Where(e => slugs.Contains(e.Slug))
            .Select(e => e.Slug).ToListAsync(cancellationToken);
        var categories = await db.EventCategories.ToDictionaryAsync(c => c.Slug, c => c.Id, cancellationToken);
        var policies = await db.ApprovalPolicies.ToDictionaryAsync(p => p.Name, cancellationToken);

        foreach (var demo in Events.Where(e => !existing.Contains(e.Slug)))
        {
            AddEvent(demo, categories[demo.Category], venues, equipment, policies);
        }
    }

    private void AddEvent(
        DemoEvent demo, Guid categoryId, Dictionary<string, Venue> venues, Dictionary<string, Equipment> equipment,
        Dictionary<string, ApprovalPolicy> policies)
    {
        var organizer = _users["organizer"];
        DateTime? startsAt = demo.StartInDays is { } days ? _today.AddDays(days).Add(LocalTenAm) : null;
        DateTime? endsAt = startsAt?.AddHours(demo.Hours);
        var path = PathTo(demo.Status);
        var times = TransitionTimes(path, startsAt, endsAt);
        DateTime At(EventStatus status) => times[status];
        bool Reached(EventStatus status) => times.ContainsKey(status);

        var ev = new Event
        {
            OrganizerId = organizer,
            CategoryId = categoryId,
            Title = demo.Title,
            Slug = demo.Slug,
            Description = "Demo event created by the seed. Not a real event.",
            Status = demo.Status,
            StartsAt = startsAt,
            EndsAt = endsAt,
            TimeZone = TimeZone,
            ExpectedAttendance = demo.Attendance,
            Visibility = Reached(EventStatus.Published) ? EventVisibility.Public : EventVisibility.Private,
            PublishedAt = Reached(EventStatus.Published) ? At(EventStatus.Published) : null,
        };
        db.Events.Add(ev);

        EventStatus? previous = null;
        foreach (var status in path)
        {
            db.EventStatusHistory.Add(new EventStatusHistory
            {
                EventId = ev.Id,
                FromStatus = previous,
                ToStatus = status,
                ChangedBy = ChangedBy(status),
                Reason = status == EventStatus.ChangesRequested ? "Demo: please reduce the venue cost." : null,
                ChangedAt = At(status),
            });
            previous = status;
        }

        if (!Reached(EventStatus.Submitted))
        {
            return;
        }

        var request = new EventRequest
        {
            EventId = ev.Id,
            Version = 1,
            Objectives = $"Demo planning request for \"{demo.Title}\".",
            Requirements = """{"source":"demo-seed"}""",
            PreferredWindow = startsAt is { } s && endsAt is { } e ? new TimeWindow(s, e) : null,
            ExpectedAttendance = demo.Attendance,
            BudgetLimit = demo.BudgetLimit,
            Currency = Currency,
            SubmittedBy = organizer,
            SubmittedAt = At(EventStatus.Submitted),
        };
        db.EventRequests.Add(request);

        if (!Reached(EventStatus.Planning))
        {
            return;
        }

        var failed = demo.Status == EventStatus.PlanningFailed;
        var workflowStart = At(EventStatus.Planning);
        var workflow = new AiWorkflow
        {
            EventId = ev.Id,
            EventRequestId = request.Id,
            Status = failed ? AiWorkflowStatus.Failed : AiWorkflowStatus.Succeeded,
            StartedAt = workflowStart,
            FinishedAt = workflowStart.AddMinutes(3),
            Error = failed ? "Demo seed: example planning failure. No AI service was called." : null,
            TriggeredBy = organizer,
        };
        db.AiWorkflows.Add(workflow);

        if (failed || demo.Venue is null || startsAt is null || endsAt is null)
        {
            return;
        }

        var venue = venues[demo.Venue];
        var window = new TimeWindow(startsAt.Value, endsAt.Value);
        var proposal = new AiProposal
        {
            WorkflowId = workflow.Id,
            EventId = ev.Id,
            Version = 1,
            SchemaVersion = "1.0",
            Payload = DemoPayload,
            Status = ProposalStatus(demo.Status),
            ExecutedAt = Reached(EventStatus.Scheduled) ? At(EventStatus.Scheduled) : null,
            ExecutedBy = Reached(EventStatus.Scheduled) ? organizer : null,
        };
        db.AiProposals.Add(proposal);

        var allocations = new (Equipment Item, int Quantity)[]
        {
            (equipment[Chairs], demo.Attendance), (equipment[Projector], 1), (equipment[MicKit], 2),
        };
        var catering = demo.Attendance * 2_500m;
        var rank = 1;
        db.AiProposalItems.Add(new AiProposalItem
        {
            ProposalId = proposal.Id, ItemType = ProposalItemType.Venue, VenueId = venue.Id,
            StartsAt = window.Start, EndsAt = window.End, Rank = rank++,
        });
        foreach (var (item, quantity) in allocations)
        {
            db.AiProposalItems.Add(new AiProposalItem
            {
                ProposalId = proposal.Id, ItemType = ProposalItemType.Equipment, EquipmentId = item.Id, Quantity = quantity,
                StartsAt = window.Start, EndsAt = window.End, Rank = rank++,
            });
        }

        db.AiProposalItems.Add(new AiProposalItem
        {
            ProposalId = proposal.Id, ItemType = ProposalItemType.Cost, Amount = catering,
            CostCategory = BudgetCategory.Catering, Rank = rank, Notes = "Catering estimate (demo).",
        });

        if (!Reached(EventStatus.UnderReview))
        {
            return;
        }

        AddApproval(demo, ev.Id, proposal.Id, policies, At(EventStatus.UnderReview), times);

        if (!Reached(EventStatus.Approved))
        {
            return;
        }

        // Approved: the proposal's resources are held. Scheduled and later: executed and confirmed.
        var confirmed = Reached(EventStatus.Scheduled);
        var confirmedAt = confirmed ? At(EventStatus.Scheduled) : (DateTime?)null;
        var venuePrice = venue.HourlyRate * demo.Hours;
        db.VenueReservations.Add(new VenueReservation
        {
            VenueId = venue.Id,
            EventId = ev.Id,
            During = window,
            Status = confirmed ? BookingStatus.Confirmed : BookingStatus.Held,
            HoldExpiresAt = confirmed ? null : _now.AddDays(14),
            ProposalId = proposal.Id,
            Price = venuePrice,
            Currency = Currency,
            ConfirmedBy = confirmed ? _users["venues"] : null,
            ConfirmedAt = confirmedAt,
        });

        foreach (var (item, quantity) in allocations)
        {
            db.ResourceAllocations.Add(new ResourceAllocation
            {
                EquipmentId = item.Id,
                EventId = ev.Id,
                Quantity = quantity,
                During = window,
                Status = confirmed ? BookingStatus.Confirmed : BookingStatus.Held,
                HoldExpiresAt = confirmed ? null : _now.AddDays(14),
                ProposalId = proposal.Id,
                ConfirmedBy = confirmed ? _users["resources"] : null,
                ConfirmedAt = confirmedAt,
            });
        }

        var budget = new EventBudget
        {
            EventId = ev.Id,
            Currency = Currency,
            TotalLimit = demo.BudgetLimit,
            Status = confirmed ? BudgetStatus.Locked : BudgetStatus.Draft,
            LockedAt = confirmedAt,
            LockedBy = confirmed ? organizer : null,
        };
        db.EventBudgets.Add(budget);

        var lines = new List<(BudgetCategory Category, string Description, decimal Quantity, decimal UnitCost)>
        {
            (BudgetCategory.Venue, $"{venue.Name}, {demo.Hours} h", demo.Hours, venue.HourlyRate),
        };
        lines.AddRange(allocations.Select(a => (BudgetCategory.Equipment, a.Item.Name, (decimal)a.Quantity, a.Item.DailyRate)));
        lines.Add((BudgetCategory.Catering, "Catering per guest", demo.Attendance, 2_500m));
        var subtotal = lines.Sum(l => MoneyMath.LineAmount(l.Quantity, l.UnitCost));
        lines.Add((BudgetCategory.Other, "Contingency (5%)", 1m, MoneyMath.Round(subtotal * 0.05m)));

        foreach (var line in lines)
        {
            db.BudgetItems.Add(new BudgetItem
            {
                BudgetId = budget.Id,
                Category = line.Category,
                Description = line.Description,
                Quantity = line.Quantity,
                UnitCost = line.UnitCost,
                Amount = MoneyMath.LineAmount(line.Quantity, line.UnitCost),
            });
        }

        if (Reached(EventStatus.Published))
        {
            AddTicketing(demo, ev.Id, startsAt.Value, At(EventStatus.Published));
        }
    }

    private void AddApproval(
        DemoEvent demo, Guid eventId, Guid proposalId, Dictionary<string, ApprovalPolicy> policies, DateTime requestedAt,
        Dictionary<EventStatus, DateTime> times)
    {
        var policy = policies[demo.BudgetLimit > ReferenceData.HighValueThreshold
            ? ReferenceData.HighValuePolicyName
            : ReferenceData.StandardPolicyName];

        var (status, closedAt) = demo.Status switch
        {
            EventStatus.UnderReview => (ApprovalRequestStatus.Pending, (DateTime?)null),
            EventStatus.ChangesRequested => (ApprovalRequestStatus.ChangesRequested, times[EventStatus.ChangesRequested]),
            _ => (ApprovalRequestStatus.Approved, times[EventStatus.Approved]),
        };

        var request = new ApprovalRequest
        {
            EventId = eventId,
            ProposalId = proposalId,
            PolicyId = policy.Id,
            RequiredRoleId = policy.RequiredRoleId,
            MinApprovals = policy.MinApprovals,
            Status = status,
            RequestedBy = _users["organizer"],
            RequestedAt = requestedAt,
            ClosedAt = closedAt,
        };
        db.ApprovalRequests.Add(request);

        string[] approvers = ["approver", "approver2"];
        var decisions = status switch
        {
            ApprovalRequestStatus.Pending => policy.MinApprovals - 1, // under review: still waiting for the last approval
            ApprovalRequestStatus.ChangesRequested => 1,
            _ => policy.MinApprovals,
        };

        for (var i = 0; i < decisions; i++)
        {
            var changes = status == ApprovalRequestStatus.ChangesRequested;
            db.ApprovalDecisions.Add(new ApprovalDecision
            {
                RequestId = request.Id,
                ApproverId = _users[approvers[i]],
                RoleId = policy.RequiredRoleId,
                Decision = changes ? ApprovalDecisionType.RequestChanges : ApprovalDecisionType.Approve,
                Comment = changes ? "Demo: please reduce the venue cost." : null,
                DecidedAt = (closedAt ?? requestedAt.AddHours(6)).AddMinutes(-30 * (decisions - 1 - i)),
            });
        }
    }

    private void AddTicketing(DemoEvent demo, Guid eventId, DateTime startsAt, DateTime publishedAt)
    {
        var completed = demo.Status == EventStatus.Completed;
        var standard = new TicketType
        {
            EventId = eventId, Name = "Standard", Price = completed ? 1_500m : 2_500m, Currency = Currency,
            Capacity = 250, SalesStartsAt = publishedAt, SalesEndsAt = startsAt,
        };
        db.TicketTypes.Add(standard);

        (string User, TicketType Type)[] registrations;
        if (completed)
        {
            registrations = [("attendee", standard), ("attendee2", standard), ("attendee3", standard)];
        }
        else
        {
            // VIP is full (2 of 2), so it has a waitlist.
            var vip = new TicketType
            {
                EventId = eventId, Name = "VIP", Price = 7_500m, Currency = Currency, Capacity = 2,
                SalesStartsAt = publishedAt, SalesEndsAt = startsAt,
            };
            db.TicketTypes.Add(vip);
            registrations =
            [
                ("attendee", vip), ("attendee2", vip), ("attendee3", standard), ("venues", standard), ("resources", standard),
            ];

            var position = 1;
            foreach (var user in new[] { "attendee3", "approver2" })
            {
                db.Waitlist.Add(new WaitlistEntry { EventId = eventId, UserId = _users[user], TicketTypeId = vip.Id, Position = position++ });
            }
        }

        for (var i = 0; i < registrations.Length; i++)
        {
            var (user, type) = registrations[i];
            type.Sold++;
            var registeredAt = publishedAt.AddHours(2 + i);
            var registration = new EventRegistration
            {
                EventId = eventId, UserId = _users[user], TicketTypeId = type.Id, RegisteredAt = registeredAt,
            };
            db.EventRegistrations.Add(registration);

            var checkedIn = completed && i < 2;
            var ticket = new Ticket
            {
                RegistrationId = registration.Id,
                Code = NewTicketCode(),
                Status = checkedIn ? TicketStatus.Used : TicketStatus.Valid,
                IssuedAt = registeredAt,
            };
            db.Tickets.Add(ticket);

            if (checkedIn)
            {
                db.CheckIns.Add(new CheckIn
                {
                    TicketId = ticket.Id,
                    CheckedInAt = startsAt.AddMinutes(15 + (5 * i)),
                    CheckedInBy = _users["organizer"],
                    DeviceInfo = "demo-seed",
                });
            }
        }
    }

    private Guid? ChangedBy(EventStatus status) => status switch
    {
        EventStatus.Draft or EventStatus.Submitted or EventStatus.UnderReview or EventStatus.Scheduled
            or EventStatus.Published => _users["organizer"],
        EventStatus.Approved or EventStatus.ChangesRequested => _users["approver"],
        _ => null, // system transitions (planning, completion)
    };

    private static EventStatus[] PathTo(EventStatus target) => target switch
    {
        EventStatus.PlanningFailed => [EventStatus.Draft, EventStatus.Submitted, EventStatus.Planning, EventStatus.PlanningFailed],
        EventStatus.ChangesRequested =>
        [
            EventStatus.Draft, EventStatus.Submitted, EventStatus.Planning, EventStatus.ProposalReady,
            EventStatus.UnderReview, EventStatus.ChangesRequested,
        ],
        _ => HappyPath[..(Array.IndexOf(HappyPath, target) + 1)],
    };

    /// <summary>
    /// Transitions two days apart, ending well before today (or before the event for past events);
    /// completion is recorded shortly after the event ends.
    /// </summary>
    private Dictionary<EventStatus, DateTime> TransitionTimes(EventStatus[] path, DateTime? startsAt, DateTime? endsAt)
    {
        var anchor = startsAt is { } start && start < _today ? start.Date : _today;
        var origin = anchor.AddDays(-24).Add(LocalTenAm);
        var times = new Dictionary<EventStatus, DateTime>();
        for (var i = 0; i < path.Length; i++)
        {
            times[path[i]] = path[i] == EventStatus.Completed && endsAt is { } end ? end.AddHours(2) : origin.AddDays(2 * i);
        }

        return times;
    }

    private static AiProposalStatus ProposalStatus(EventStatus status) => status switch
    {
        EventStatus.ProposalReady => AiProposalStatus.Validated,
        EventStatus.UnderReview => AiProposalStatus.UnderReview,
        EventStatus.ChangesRequested => AiProposalStatus.Rejected,
        EventStatus.Approved => AiProposalStatus.Approved,
        _ => AiProposalStatus.Executed,
    };

    private static string Email(string key) => $"{key}@{EmailDomain}";

    private static string NewTicketCode() => "DEMO-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(6));
}
