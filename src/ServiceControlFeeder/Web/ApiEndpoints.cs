using ServiceControlFeeder.Hosting;
using ServiceControlFeeder.Simulation;

namespace ServiceControlFeeder.Web;

public static class ApiEndpoints
{
    public static void MapFeederApi(this WebApplication app)
    {
        app.MapGet("/api/state", (SimulationState state, Stats stats, FloodCoordinator flood, SnapshotHolder holder) =>
            Results.Ok(holder.Latest ?? SnapshotBuilder.Build(state, stats, flood)));

        app.MapPost("/api/state/running", (RunningUpdateDto dto, SimulationState state) =>
        {
            state.Running = dto.Running;
            return Results.Ok(new { state.Running });
        });

        app.MapPost("/api/endpoints/{name}", (string name, EndpointUpdateDto dto, SimulationState state) =>
        {
            if (!state.TryGet(name, out var ep))
            {
                return Results.NotFound(new { error = $"Unknown endpoint '{name}'." });
            }

            if (dto.Enabled.HasValue) ep.Enabled = dto.Enabled.Value;
            if (dto.MessagesPerSecond.HasValue) ep.MessagesPerSecond = Math.Max(0, dto.MessagesPerSecond.Value);
            if (dto.ProcessingTimeMinMs.HasValue) ep.ProcessingTimeMinMs = Math.Max(0, dto.ProcessingTimeMinMs.Value);
            if (dto.ProcessingTimeMaxMs.HasValue) ep.ProcessingTimeMaxMs = Math.Max(0, dto.ProcessingTimeMaxMs.Value);
            if (dto.CriticalTimeMinMs.HasValue) ep.CriticalTimeMinMs = Math.Max(0, dto.CriticalTimeMinMs.Value);
            if (dto.CriticalTimeMaxMs.HasValue) ep.CriticalTimeMaxMs = Math.Max(0, dto.CriticalTimeMaxMs.Value);
            if (dto.ErrorRatePercent.HasValue) ep.ErrorRatePercent = Math.Clamp(dto.ErrorRatePercent.Value, 0, 100);

            // Keep ranges ordered regardless of which thumb moved.
            if (ep.ProcessingTimeMinMs > ep.ProcessingTimeMaxMs)
                (ep.ProcessingTimeMinMs, ep.ProcessingTimeMaxMs) = (ep.ProcessingTimeMaxMs, ep.ProcessingTimeMinMs);
            if (ep.CriticalTimeMinMs > ep.CriticalTimeMaxMs)
                (ep.CriticalTimeMinMs, ep.CriticalTimeMaxMs) = (ep.CriticalTimeMaxMs, ep.CriticalTimeMinMs);

            return Results.Ok();
        });

        app.MapGet("/api/flood", (FloodCoordinator flood) =>
        {
            var s = flood.Status;
            return Results.Ok(new FloodDto(s.Active, s.Kind, s.Endpoint, s.Sent, s.Target));
        });

        app.MapPost("/api/flood", (FloodRequestDto dto, FloodCoordinator flood) =>
            flood.TryStart(dto.Kind, dto.Count, dto.Rate, dto.Endpoint, out var error)
                ? Results.Ok()
                : Results.BadRequest(new { error }));
    }
}
