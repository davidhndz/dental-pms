using System.Security.Cryptography;
using System.Text;
using DentalPMS.Api.Features.Appliances;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>
/// Optional, demo-only data that makes the Production board look like a working practice: about thirty synthetic
/// patients with appliances in every stage. Times are relative to the moment of seeding. Everything is written
/// directly with entities and respects the same overlap rules the booking service enforces.
/// </summary>
internal static class ProductionShowcaseSeed
{
    private enum State { NeedsOrder, Proposed, Waiting, Scheduled, Late, Printing, PrintDone, Finishing, Ready, Fitted, Failed }

    // Live states use an explicit printer and a start offset in minutes from now. Planned states pick the first
    // free compatible printer from a local day, hour and minute. Visit is a local day offset and hour, or null.
    private sealed record Spec(State State, int Appliance, int Printer = 0, int Offset = 0, int Day = 0, int Hour = 9,
        int Minute = 0, int? VisitDay = null, int VisitHour = 10, int? Tooth = null);

    private static readonly Spec[] Specs =
    [
        new(State.Printing, 16, Printer: 3, Offset: -150),
        new(State.Printing, 14, Printer: 10, Offset: -55, VisitDay: 2, VisitHour: 10),
        new(State.Printing, 7, Printer: 11, Offset: -40, VisitDay: 1, VisitHour: 11),
        new(State.Finishing, 13, Printer: 4, Offset: -55),
        new(State.PrintDone, 11, Printer: 12, Offset: -52, VisitDay: 1, VisitHour: 14),
        new(State.Failed, 15, Printer: 5, Offset: -130, VisitDay: 1, VisitHour: 9, Tooth: 19),
        new(State.Scheduled, 7, Day: 0, Hour: 14, Minute: 0, VisitDay: 2, VisitHour: 9),
        new(State.Scheduled, 10, Day: 0, Hour: 15, VisitDay: 2, VisitHour: 11),
        new(State.Scheduled, 11, Day: 1, Hour: 9, VisitDay: 2, VisitHour: 14),
        new(State.Scheduled, 12, Day: 1, Hour: 10, VisitDay: 3, VisitHour: 9),
        new(State.Scheduled, 15, Day: 1, Hour: 11, VisitDay: 2, VisitHour: 15, Tooth: 30),
        new(State.Scheduled, 13, Day: 1, Hour: 13, VisitDay: 3, VisitHour: 11),
        new(State.Scheduled, 14, Day: 2, Hour: 9, VisitDay: 4, VisitHour: 10),
        new(State.Scheduled, 16, Day: 2, Hour: 10, VisitDay: 4, VisitHour: 14),
        new(State.Scheduled, 7, Day: 3, Hour: 9, VisitDay: 5, VisitHour: 10),
        new(State.Scheduled, 11, Day: 3, Hour: 11, VisitDay: 5, VisitHour: 13),
        new(State.Late, 7, Day: 1, Hour: 13),
        new(State.Waiting, 10, Day: 5),
        new(State.Waiting, 11, Day: 4),
        new(State.NeedsOrder, 16),
        new(State.NeedsOrder, 14),
        new(State.Proposed, 7),
        new(State.Ready, 7, Offset: -300, VisitDay: 0, VisitHour: 16),
        new(State.Ready, 11, Offset: -1500, VisitDay: 1, VisitHour: 9),
        new(State.Ready, 12, Offset: -600, VisitDay: 1, VisitHour: 15),
        new(State.Fitted, 7, Offset: -2800, VisitDay: -1, VisitHour: 10),
        new(State.Fitted, 11, Offset: -3000, VisitDay: -1, VisitHour: 14),
        // Older finished work, so the unit economics page has a month of history. These fall outside the board's fitted window.
        new(State.Fitted, 7, Offset: -12000, VisitDay: -8, VisitHour: 10),
        new(State.Fitted, 15, Offset: -14500, VisitDay: -10, VisitHour: 11, Tooth: 14),
        new(State.Fitted, 10, Offset: -17000, VisitDay: -12, VisitHour: 9),
        new(State.Fitted, 14, Offset: -19500, VisitDay: -14, VisitHour: 13),
        new(State.Fitted, 7, Offset: -22000, VisitDay: -16, VisitHour: 15),
        new(State.Fitted, 11, Offset: -24500, VisitDay: -18, VisitHour: 10),
        new(State.Fitted, 15, Offset: -27000, VisitDay: -20, VisitHour: 14, Tooth: 8),
        new(State.Fitted, 13, Offset: -29500, VisitDay: -22, VisitHour: 9),
        new(State.Fitted, 7, Offset: -32000, VisitDay: -24, VisitHour: 11),
        new(State.Fitted, 12, Offset: -34500, VisitDay: -26, VisitHour: 16),
        new(State.Fitted, 16, Offset: -37000, VisitDay: -28, VisitHour: 10),
        new(State.Fitted, 15, Offset: -39500, VisitDay: -30, VisitHour: 13, Tooth: 3),
        new(State.Fitted, 14, Offset: -42000, VisitDay: -32, VisitHour: 9),
        new(State.Fitted, 10, Offset: -44500, VisitDay: -35, VisitHour: 14)
    ];

    private static readonly (string First, string Last)[] Names =
    [
        ("Avery", "Morales"), ("Jordan", "Ellison"), ("Priya", "Shah"), ("Marcus", "Whitfield"), ("Luz", "Herrera"),
        ("Owen", "Takahashi"), ("Elena", "Petrov"), ("Darius", "Coleman"), ("Hana", "Yamamoto"), ("Gabe", "Sullivan"),
        ("Imani", "Brooks"), ("Felix", "Andersson"), ("Noor", "Haddad"), ("Caleb", "Ortiz"), ("Sofia", "Lindqvist"),
        ("Maya", "Kowalski"), ("Dev", "Raman"), ("Lena", "Fischer"), ("Omar", "Said"), ("Ines", "Duarte"),
        ("Theo", "Nakamura"), ("Greta", "Holm"), ("Ravi", "Kapoor"), ("Nora", "Quinn"), ("Sam", "Abara"),
        ("Willa", "Frost"), ("Hugo", "Marchetti"), ("Tobias", "Rhodes"), ("Amara", "Okafor"), ("Liam", "Fitzgerald"), ("Yuki", "Tanaka"), ("Rosa", "Delgado"),
        ("Ethan", "Novak"), ("Zara", "Qureshi"), ("Miles", "Hartley"), ("Cleo", "Dubois"), ("Arjun", "Mehta"),
        ("Tessa", "Brandt"), ("Isaac", "Romero")
    ];

    public static async Task ApplyAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token,
        ShowcaseScanLibrary? library = null)
    {
        if (await database.TreatmentPlans.AnyAsync(item => item.Id == DemoSeed.DemoId(40, 1), token)) return;
        var profiles = await database.ApplianceProfiles.AsNoTracking().ToDictionaryAsync(item => item.Id, token);
        var providers = await database.Providers.Include(item => item.Staff).Where(item => item.Active && item.Staff.Active)
            .OrderBy(item => item.Id).ToListAsync(token);
        var rooms = await database.Operatories.Where(item => item.Active).OrderBy(item => item.Id).ToListAsync(token);
        var visitType = await database.AppointmentTypes.SingleOrDefaultAsync(item => item.Id == DemoSeed.DemoId(9, 4), token);
        if (profiles.Count == 0 || providers.Count == 0 || rooms.Count == 0 || visitType is null) return;

        await AddPrintersAsync(database, profiles.Values.Select(item => item.CompatibilityTag).Distinct().ToArray(), token);
        var printers = await database.Printers.AsNoTracking().OrderBy(item => item.Id).ToListAsync(token);
        var stations = await database.PostProcessingStations.AsNoTracking().OrderBy(item => item.Id).ToListAsync(token);
        var staff = await database.Staff.Where(item => item.Active && (item.Id == DemoSeed.DemoId(1, 1) || item.Id == DemoSeed.DemoId(1, 3)))
            .OrderBy(item => item.Id).ToListAsync(token);
        if (printers.Count == 0 || stations.Count == 0 || staff.Count == 0) return;

        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token));
        var busy = new Dictionary<Guid, List<(DateTimeOffset Start, DateTimeOffset End)>>();
        foreach (var reservation in await database.Reservations.AsNoTracking().Where(item => item.ReleasedAt == null).ToListAsync(token))
            Block(busy, reservation.ResourceId, reservation.StartAt, reservation.EndAt);
        var hours = (await database.ResourceAvailability.AsNoTracking().ToListAsync(token)).GroupBy(item => item.ResourceId)
            .ToDictionary(group => group.Key, group => group.Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)).ToList());
        var practiceHours = await database.PracticeHours.Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)).ToListAsync(token);

        bool Free(Guid resource, DateTimeOffset start, DateTimeOffset end) =>
            !busy.TryGetValue(resource, out var list) || !list.Any(item => item.Start < end && item.End > start);
        bool Open(Guid resource, DateTimeOffset start, DateTimeOffset end) =>
            hours.TryGetValue(resource, out var list) && ScheduleTime.Covers(list, start, end, zone);
        bool Usable(Guid resource, DateTimeOffset start, DateTimeOffset end) => Free(resource, start, end) && Open(resource, start, end);
        DateTimeOffset Local(int days, int hour, int minute)
        {
            var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime).AddDays(days);
            while (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) date = date.AddDays(days < 0 ? -1 : 1);
            var local = date.ToDateTime(new TimeOnly(hour, minute));
            if (zone.IsInvalidTime(local)) local = local.AddHours(1);
            return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
        }

        var actor = DemoSeed.DemoId(1, 1);
        var frontDesk = DemoSeed.DemoId(1, 2);
        var created = 0;
        var tasks = new List<ProductionTask>();
        var reservations = new List<ResourceReservation>();
        // Real scans are written after the rest, one file at a time, so a large library never sits in memory at once.
        var realScans = new List<(Guid Id, string Name, string Arch, int Pick)>();
        var picks = new Dictionary<string, int>();
        // A few showcase patients are on the demo in-network fee schedule, so its fees show up in the presentation.
        var ppo = await database.FeeSchedules.AnyAsync(item => item.Id == DemoSeed.DemoId(45, 1), token)
            ? DemoSeed.DemoId(45, 1)
            : (Guid?)null;

        for (var index = 0; index < Specs.Length; index++)
        {
            var number = index + 1;
            var spec = Specs[index];
            var profile = profiles[DemoSeed.DemoId(10, spec.Appliance)];
            var procedure = await database.Procedures.AsNoTracking().SingleAsync(item => item.Id == DemoSeed.DemoId(10, spec.Appliance), token);
            var provider = providers[index % providers.Count];
            var (first, last) = Names[index % Names.Length];

            var patientResource = new SchedulableResource { Id = DemoSeed.DemoId(8, 100 + number), Type = "Patient" };
            var patient = new Patient
            {
                Id = DemoSeed.DemoId(7, 100 + number),
                ResourceId = patientResource.Id,
                Resource = patientResource,
                PatientNumber = $"PT-{1100 + number}",
                FirstName = first,
                LastName = last,
                SearchName = PatientSearch.Normalize($"{first} {last}"),
                BirthDate = new DateOnly(1962 + index * 2 % 40, index % 12 + 1, 3 + index % 20),
                Phone = $"555-020-{1000 + number}",
                Email = $"showcase{number}@example.test",
                PrimaryProviderId = provider.Id,
                FeeScheduleId = number is 2 or 4 ? ppo : null
            };
            patient.Initialize(frontDesk, now.AddDays(-30));
            database.Patients.Add(patient);

            var plan = new TreatmentPlan { Id = DemoSeed.DemoId(40, number), PatientId = patient.Id, ProviderId = provider.Id, Name = "Appliance plan" };
            plan.Initialize(provider.StaffId, now.AddDays(-20));
            database.TreatmentPlans.Add(plan);
            var item = new TreatmentItem
            {
                Id = DemoSeed.DemoId(41, number),
                PlanId = plan.Id,
                CatalogId = procedure.Id,
                ProcedureName = procedure.Name,
                ProcedureCode = procedure.Code,
                ToothNumber = spec.Tooth,
                QuotedFee = procedure.Fee,
                DurationMinutes = procedure.DurationMinutes
            };
            item.Initialize(provider.StaffId, now.AddDays(-20));
            database.TreatmentItems.Add(item);
            if (spec.State == State.Proposed)
            {
                created++;
                continue;
            }

            item.TryTransition(TreatmentStatus.Accepted, provider.StaffId, now.AddDays(-18));
            database.TreatmentDecisions.Add(new TreatmentDecision
            {
                Id = Guid.NewGuid(),
                TreatmentItemId = item.Id,
                Decision = TreatmentStatus.Accepted,
                RecordedById = frontDesk,
                RecordedAt = now.AddDays(-18),
                QuotedFee = procedure.Fee
            });
            if (spec.State == State.NeedsOrder)
            {
                created++;
                continue;
            }

            var content = Encoding.ASCII.GetBytes($"solid showcase{number}\nendsolid showcase{number}\n");
            var arch = ShowcaseScanLibrary.ArchFor(spec.Tooth, number);
            var scanName = $"{last.ToLowerInvariant()}-{profile.Category.Split(' ')[0].ToLowerInvariant()}";
            if (library is not null)
            {
                var pick = picks.GetValueOrDefault(arch);
                picks[arch] = pick + 1;
                realScans.Add((DemoSeed.DemoId(42, number), scanName, arch, pick));
            }

            var scan = new PatientScan
            {
                Id = DemoSeed.DemoId(42, number),
                PatientId = patient.Id,
                FileName = $"{scanName}-scan.stl",
                Format = "stl",
                Arch = arch,
                SizeBytes = content.Length,
                Sha256 = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant(),
                Content = content,
                UploadedById = frontDesk,
                UploadedAt = now.AddDays(-3)
            };
            database.PatientScans.Add(scan);

            var setup = profile.SetupMinutes;
            var print = profile.PrintMinutes;
            var unload = profile.UnloadMinutes;
            var post = profile.PostProcessMinutes;
            var live = spec.State is State.Printing or State.PrintDone or State.Finishing or State.Failed;
            var past = spec.State is State.Ready or State.Fitted;
            var compatible = printers.Where(printer => printer.Active && printer.CompatibilityTags.Contains(profile.CompatibilityTag)).ToList();
            var printer = live ? printers.Single(candidate => candidate.Id == DemoSeed.DemoId(25, spec.Printer)) : compatible.FirstOrDefault();
            if (printer is null)
            {
                created++;
                continue;
            }

            var start = live ? now.AddMinutes(spec.Offset) : past ? now.AddMinutes(spec.Offset - setup - print - unload - post) : Local(spec.Day, spec.Hour, spec.Minute);
            // Planned work must start in the future whatever time of day the demo is seeded.
            if (!live && !past && spec.State != State.Waiting && start < now.AddMinutes(45))
                start = Local(spec.Day + 1, spec.Hour, spec.Minute);
            Guid? setupStaff = null, unloadStaff = null, postStaff = null, station = null;
            if (spec.State is State.Waiting)
            {
                start = default;
            }
            else if (!live && !past)
            {
                // Planned work: slide forward in 15-minute steps until a compatible printer, people and station are free.
                var placed = false;
                for (var step = 0; step < 96 && !placed; step++)
                {
                    var s = start.AddMinutes(step * 15);
                    var setupEnd = s.AddMinutes(setup);
                    var printEnd = setupEnd.AddMinutes(print);
                    var unloadEnd = printEnd.AddMinutes(unload);
                    var ready = unloadEnd.AddMinutes(post);
                    foreach (var candidate in compatible)
                    {
                        if (!Usable(candidate.ResourceId, s, unloadEnd)) continue;
                        var a = staff.FirstOrDefault(person => Usable(person.ResourceId, s, setupEnd));
                        var b = staff.FirstOrDefault(person => Usable(person.ResourceId, printEnd, unloadEnd));
                        var c = staff.FirstOrDefault(person => Usable(person.ResourceId, unloadEnd, ready));
                        var d = stations.FirstOrDefault(candidateStation => Usable(candidateStation.ResourceId, unloadEnd, ready));
                        if (a is null || b is null || c is null || d is null) continue;

                        printer = candidate;
                        setupStaff = a.Id;
                        unloadStaff = b.Id;
                        postStaff = c.Id;
                        station = d.Id;
                        start = s;
                        placed = true;
                        break;
                    }
                }

                if (!placed)
                {
                    created++;
                    continue;
                }
            }

            var plannedSetupEnd = start.AddMinutes(setup);
            var plannedPrintEnd = plannedSetupEnd.AddMinutes(print);
            var plannedUnloadEnd = plannedPrintEnd.AddMinutes(unload);
            var plannedReady = plannedUnloadEnd.AddMinutes(post);

            // A fitting visit, when the case has one, comes from free provider time after the part is ready.
            Appointment? visit = null;
            if (spec.VisitDay is int visitDay)
            {
                var desired = Local(visitDay, spec.VisitHour, 0);
                if (visitDay >= 0 && desired < now.AddHours(1)) desired = Local(visitDay + 1, spec.VisitHour, 0);
                if (!past && !live && desired < plannedReady.AddMinutes(profile.DeliveryBufferMinutes))
                    desired = plannedReady.AddMinutes(profile.DeliveryBufferMinutes);
                visit = TryPlaceVisit(database, patient, provider, rooms, visitType, practiceHours, hours, Free, Block, busy, zone,
                    desired, now, frontDesk, past && visitDay < 0 || spec.State == State.Fitted);
            }

            var requirement = new FabricationRequirement
            {
                Id = DemoSeed.DemoId(43, number),
                TreatmentItemId = item.Id,
                DeliveryAppointmentId = visit?.Id,
                // With a fitting, the fitting is the deadline; only a case without one carries its own due time.
                RequiredBy = visit is not null ? null : spec.State == State.Late ? plannedReady.AddMinutes(-30) : Local(spec.Day + 7, 12, 0),
                InputReadyAt = now.AddDays(-3),
                InputReadyById = frontDesk,
                ScanId = scan.Id,
                CompatibilityTag = profile.CompatibilityTag
            };
            requirement.Initialize(frontDesk, now.AddDays(-3));
            database.FabricationRequirements.Add(requirement);
            if (spec is { State: State.Scheduled, Appliance: 15 })
            {
                // The chairside crown waits on a design from SprintRay AI that the dentist hasn't reviewed yet.
                requirement.Design = DesignStatus.Review;
                requirement.DesignStartedAt = now.AddHours(-1);
                var revision = Features.Designs.DesignOrderEndpoints.NewRevision(requirement.Id, 1, Features.Designs.DesignService.SprintRayAi,
                    "Match the shade of the neighbouring teeth", null, frontDesk, now.AddHours(-1));
                revision.Status = Features.Designs.RevisionStatus.Ready;
                revision.ReadyAt = now.AddMinutes(-50);
                revision.Summary = Features.Designs.DesignServices.Describe(item.ProcedureName, item.ToothNumber, revision);
                database.DesignRevisions.Add(revision);
            }
            if (visit is not null)
            {
                item.TryTransition(TreatmentStatus.Scheduled, frontDesk, now.AddDays(-2));
                database.AppointmentTreatments.Add(new AppointmentTreatment
                {
                    Id = Guid.NewGuid(),
                    AppointmentId = visit.Id,
                    TreatmentItemId = item.Id,
                    AssignedById = frontDesk,
                    AssignedAt = now.AddDays(-2)
                });
                if (visit.Status is AppointmentStatus.Completed or AppointmentStatus.CheckedOut)
                    item.TryTransition(TreatmentStatus.Completed, provider.StaffId, visit.ScheduledEnd);
            }

            var job = new PrintJob
            {
                Id = DemoSeed.DemoId(44, number),
                FabricationRequirementId = requirement.Id,
                AttemptNumber = 1,
                SetupMinutes = setup,
                PrintMinutes = print,
                UnloadMinutes = unload,
                PostProcessMinutes = post,
                Status = PrintJobStatus.Queued
            };
            job.Initialize(frontDesk, now.AddDays(-3));
            if (spec.State != State.Waiting)
            {
                job.PrinterId = printer.Id;
                job.PlannedStart = start;
                job.PredictedReadyAt = plannedReady;
                job.Status = PrintJobStatus.Scheduled;
            }

            setupStaff ??= staff[0].Id;
            unloadStaff ??= staff[index % staff.Count].Id;
            postStaff ??= staff[(index + 1) % staff.Count].Id;
            station ??= stations[index % stations.Count].Id;
            ProductionTask Task(ProductionTaskType type, Guid person, Guid? place, DateTimeOffset s, DateTimeOffset e,
                ProductionTaskStatus status, DateTimeOffset? actualStart = null, DateTimeOffset? actualEnd = null) =>
                new()
                {
                    Id = Guid.NewGuid(),
                    PrintJobId = job.Id,
                    Type = type,
                    StaffId = person,
                    StationId = place,
                    PlannedStart = s,
                    PlannedEnd = e,
                    Status = status,
                    ActualStart = actualStart,
                    ActualEnd = actualEnd
                };
            ResourceReservation? Hold(Guid resource, DateTimeOffset s, DateTimeOffset e, Guid? onJob, Guid? onTask)
            {
                // Overlap would be rejected by the database, so a live task that collides is shown without a hold.
                if (!Free(resource, s, e)) return null;
                Block(busy, resource, s, e);
                return new ResourceReservation { Id = Guid.NewGuid(), ResourceId = resource, StartAt = s, EndAt = e, PrintJobId = onJob, ProductionTaskId = onTask };
            }

            void Add(ResourceReservation? reservation)
            {
                if (reservation is not null) reservations.Add(reservation);
            }

            var staffResource = staff.ToDictionary(person => person.Id, person => person.ResourceId);
            var stationResource = stations.ToDictionary(place => place.Id, place => place.ResourceId);
            switch (spec.State)
            {
                case State.Scheduled or State.Late:
                    var planned = new[]
                    {
                        Task(ProductionTaskType.Setup, setupStaff.Value, null, start, plannedSetupEnd, ProductionTaskStatus.Planned),
                        Task(ProductionTaskType.Unload, unloadStaff.Value, null, plannedPrintEnd, plannedUnloadEnd, ProductionTaskStatus.Planned),
                        Task(ProductionTaskType.PostProcess, postStaff.Value, station, plannedUnloadEnd, plannedReady, ProductionTaskStatus.Planned)
                    };
                    tasks.AddRange(planned);
                    Add(Hold(printer.ResourceId, start, plannedUnloadEnd, job.Id, null));
                    foreach (var task in planned) Add(Hold(staffResource[task.StaffId], task.PlannedStart, task.PlannedEnd, null, task.Id));
                    Add(Hold(stationResource[station.Value], plannedUnloadEnd, plannedReady, null, planned[2].Id));
                    break;
                case State.Printing or State.PrintDone:
                    job.ActualSetupAt = start;
                    job.ActualPrintAt = plannedSetupEnd;
                    job.Status = spec.State == State.Printing ? PrintJobStatus.Printing : PrintJobStatus.AwaitingUnload;
                    if (spec.State == State.PrintDone) job.ActualPrintEndAt = plannedPrintEnd;
                    var unloadTask = Task(ProductionTaskType.Unload, unloadStaff.Value, null, plannedPrintEnd, plannedUnloadEnd, ProductionTaskStatus.Planned);
                    var postTask = Task(ProductionTaskType.PostProcess, postStaff.Value, station, plannedUnloadEnd, plannedReady, ProductionTaskStatus.Planned);
                    tasks.AddRange([Task(ProductionTaskType.Setup, setupStaff.Value, null, start, plannedSetupEnd, ProductionTaskStatus.Completed, start, plannedSetupEnd), unloadTask, postTask]);
                    Add(Hold(printer.ResourceId, start, plannedUnloadEnd, job.Id, null));
                    Add(Hold(staffResource[unloadTask.StaffId], unloadTask.PlannedStart, unloadTask.PlannedEnd, null, unloadTask.Id));
                    Add(Hold(staffResource[postTask.StaffId], postTask.PlannedStart, postTask.PlannedEnd, null, postTask.Id));
                    Add(Hold(stationResource[station.Value], postTask.PlannedStart, postTask.PlannedEnd, null, postTask.Id));
                    break;
                case State.Finishing:
                    job.ActualSetupAt = start;
                    job.ActualPrintAt = plannedSetupEnd;
                    job.ActualPrintEndAt = plannedPrintEnd;
                    job.ActualReleaseAt = plannedUnloadEnd;
                    job.Status = PrintJobStatus.PostProcessing;
                    var wash = Task(ProductionTaskType.PostProcess, postStaff.Value, station, plannedUnloadEnd, plannedReady, ProductionTaskStatus.InProgress, plannedUnloadEnd);
                    tasks.AddRange([
                        Task(ProductionTaskType.Setup, setupStaff.Value, null, start, plannedSetupEnd, ProductionTaskStatus.Completed, start, plannedSetupEnd),
                        Task(ProductionTaskType.Unload, unloadStaff.Value, null, plannedPrintEnd, plannedUnloadEnd, ProductionTaskStatus.Completed, plannedPrintEnd, plannedUnloadEnd),
                        wash]);
                    Add(Hold(staffResource[wash.StaffId], wash.PlannedStart, wash.PlannedEnd, null, wash.Id));
                    Add(Hold(stationResource[station.Value], wash.PlannedStart, wash.PlannedEnd, null, wash.Id));
                    break;
                case State.Ready or State.Fitted:
                    job.ActualSetupAt = start;
                    job.ActualPrintAt = plannedSetupEnd;
                    job.ActualPrintEndAt = plannedPrintEnd;
                    job.ActualReleaseAt = plannedUnloadEnd;
                    job.ActualReadyAt = plannedReady;
                    job.Status = PrintJobStatus.Ready;
                    tasks.AddRange([
                        Task(ProductionTaskType.Setup, setupStaff.Value, null, start, plannedSetupEnd, ProductionTaskStatus.Completed, start, plannedSetupEnd),
                        Task(ProductionTaskType.Unload, unloadStaff.Value, null, plannedPrintEnd, plannedUnloadEnd, ProductionTaskStatus.Completed, plannedPrintEnd, plannedUnloadEnd),
                        Task(ProductionTaskType.PostProcess, postStaff.Value, station, plannedUnloadEnd, plannedReady, ProductionTaskStatus.Completed, plannedUnloadEnd, plannedReady)]);
                    break;
                case State.Failed:
                    job.ActualSetupAt = start;
                    job.ActualPrintAt = plannedSetupEnd;
                    job.Status = PrintJobStatus.Failed;
                    job.OutcomeReason = "Print detached from the build plate (synthetic example)";
                    tasks.Add(Task(ProductionTaskType.Setup, setupStaff.Value, null, start, plannedSetupEnd, ProductionTaskStatus.Completed, start, plannedSetupEnd));
                    break;
            }

            database.PrintJobs.Add(job);
            created++;
        }

        database.ProductionTasks.AddRange(tasks);
        await database.SaveChangesAsync(token);
        // Reservations reference jobs and tasks, so they are written after the rows they point at.
        database.Reservations.AddRange(reservations);
        await database.SaveChangesAsync(token);
        _ = created;

        foreach (var (id, name, arch, pick) in realScans)
        {
            var scan = library!.Pick(arch, pick);
            if (scan is null) continue;
            var hash = Convert.ToHexString(SHA256.HashData(scan.Content)).ToLowerInvariant();
            var (stored, compressed) = ScanStorage.Pack(scan.Content);
            await database.PatientScans.Where(item => item.Id == id).ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.Content, stored)
                .SetProperty(item => item.Compressed, compressed)
                .SetProperty(item => item.Format, scan.Format)
                // Demo branch: the Teeth3DS id in the name lets the segmentation service say whether the model saw it.
                .SetProperty(item => item.FileName, scan.Source is null
                    ? $"{name}-{scan.Arch}.{scan.Format}"
                    : $"{name}-teeth3ds-{scan.Source}-{scan.Arch}.{scan.Format}")
                .SetProperty(item => item.Arch, scan.Arch)
                .SetProperty(item => item.ToothMap, scan.ToothMap)
                .SetProperty(item => item.SizeBytes, scan.Content.LongLength)
                .SetProperty(item => item.Sha256, hash), token);
        }
    }

    private static void Block(Dictionary<Guid, List<(DateTimeOffset Start, DateTimeOffset End)>> busy, Guid resource,
        DateTimeOffset start, DateTimeOffset end)
    {
        if (!busy.TryGetValue(resource, out var list)) busy[resource] = list = [];
        list.Add((start, end));
    }

    private static Appointment? TryPlaceVisit(PmsDbContext database, Patient patient, Provider provider, List<Operatory> rooms,
        AppointmentType type, List<WeeklyHours> practiceHours, Dictionary<Guid, List<WeeklyHours>> hours,
        Func<Guid, DateTimeOffset, DateTimeOffset, bool> free,
        Action<Dictionary<Guid, List<(DateTimeOffset Start, DateTimeOffset End)>>, Guid, DateTimeOffset, DateTimeOffset> block,
        Dictionary<Guid, List<(DateTimeOffset Start, DateTimeOffset End)>> busy, TimeZoneInfo zone,
        DateTimeOffset desired, DateTimeOffset now, Guid actor, bool completed)
    {
        var providerHours = hours.GetValueOrDefault(provider.Staff.ResourceId) ?? [];
        for (var step = 0; step < 24 * 4 * 5; step++)
        {
            var start = desired.AddMinutes(step * 15);
            var end = start.AddMinutes(type.DefaultDurationMinutes);
            if (!ScheduleTime.Covers(practiceHours, start, end, zone) || !ScheduleTime.Covers(providerHours, start, end, zone)) continue;
            if (!free(provider.Staff.ResourceId, start, end)) continue;
            var room = rooms.FirstOrDefault(candidate => free(candidate.ResourceId, start, end));
            if (room is null) continue;

            var visit = new Appointment
            {
                Id = Guid.NewGuid(),
                PatientId = patient.Id,
                ProviderId = provider.Id,
                OperatoryId = room.Id,
                AppointmentTypeId = type.Id,
                ScheduledStart = start,
                ScheduledEnd = end
            };
            visit.Initialize(actor, now.AddDays(-2));
            database.Appointments.Add(visit);
            database.AppointmentEvents.Add(new AppointmentStatusEvent
            {
                Id = Guid.NewGuid(),
                AppointmentId = visit.Id,
                NewStatus = AppointmentStatus.Scheduled,
                ChangedAt = now.AddDays(-2),
                ChangedById = actor
            });
            foreach (var resource in new[] { patient.ResourceId, provider.Staff.ResourceId, room.ResourceId })
            {
                database.Reservations.Add(new ResourceReservation { Id = Guid.NewGuid(), ResourceId = resource, AppointmentId = visit.Id, StartAt = start, EndAt = end });
                block(busy, resource, start, end);
            }

            if (completed)
            {
                var previous = AppointmentStatus.Scheduled;
                foreach (var next in new[] { AppointmentStatus.CheckedIn, AppointmentStatus.InTreatment, AppointmentStatus.Completed, AppointmentStatus.CheckedOut })
                {
                    if (!visit.TryTransition(next, actor, end, null)) break;
                    database.AppointmentEvents.Add(new AppointmentStatusEvent
                    {
                        Id = Guid.NewGuid(),
                        AppointmentId = visit.Id,
                        PreviousStatus = previous,
                        NewStatus = next,
                        ChangedAt = end,
                        ChangedById = actor
                    });
                    previous = next;
                }
            }

            return visit;
        }

        return null;
    }

    private static async Task AddPrintersAsync(PmsDbContext database, string[] tags, CancellationToken token)
    {
        if (await database.Printers.AnyAsync(item => item.Id == DemoSeed.DemoId(25, 10), token)) return;

        var production = tags.Where(tag => tag != "restorative-capsule").ToArray();
        var compact = tags.Where(tag => tag is "night-guard-resin" or "ortho-retainer-resin" or "model-resin").ToArray();
        (int Index, string Name, string[] Tags)[] extra =
        [
            (10, "Pro 2 class production printer B", production),
            (11, "NanoPrint class chairside printer B", compact),
            (12, "NanoPrint class chairside printer C", compact),
            // A second press, so the failed-print example on the first one never blocks a same-day crown in the demo.
            (13, "Midas class capsule press B", ["restorative-capsule"])
        ];
        foreach (var (index, name, printerTags) in extra)
        {
            var resourceId = DemoSeed.DemoId(24, index);
            database.Resources.Add(new SchedulableResource { Id = resourceId, Type = "Printer" });
            for (var day = DayOfWeek.Monday; day <= DayOfWeek.Friday; day++)
            {
                database.ResourceAvailability.Add(new ResourceAvailability
                {
                    Id = Guid.NewGuid(),
                    ResourceId = resourceId,
                    DayOfWeek = day,
                    LocalStart = new TimeOnly(8, 0),
                    LocalEnd = new TimeOnly(17, 0)
                });
            }

            database.Printers.Add(new Printer { Id = DemoSeed.DemoId(25, index), ResourceId = resourceId, Name = name, CompatibilityTags = printerTags });
        }

        await database.SaveChangesAsync(token);
    }
}
