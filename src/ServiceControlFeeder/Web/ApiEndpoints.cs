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

        app.MapPost("/api/monitoring", async (MonitoringUpdateDto dto, EndpointHost host) =>
        {
            // Restarts the endpoints, so it can take a moment; the client shows a
            // pending state until this returns.
            await host.SetMonitoringEnabled(dto.Enabled);
            return Results.Ok(new { enabled = dto.Enabled });
        });

        app.MapPost("/api/endpoints/{name}", (string name, EndpointUpdateDto dto, SimulationState state) =>
        {
            if (!state.TryGet(name, out var ep))
            {
                return Results.NotFound(new { error = $"Unknown endpoint '{name}'." });
            }

            if (dto.Enabled.HasValue) ep.Enabled = dto.Enabled.Value;
            if (dto.MessagesPerSecond.HasValue) ep.MessagesPerSecond = Math.Max(0, dto.MessagesPerSecond.Value);
            if (dto.ProcessingTimeMs.HasValue) ep.ProcessingTimeMs = Math.Max(0, dto.ProcessingTimeMs.Value);
            if (dto.ProcessingJitterMs.HasValue) ep.ProcessingJitterMs = Math.Max(0, dto.ProcessingJitterMs.Value);
            if (dto.CriticalTimeMs.HasValue) ep.CriticalTimeMs = Math.Max(0, dto.CriticalTimeMs.Value);
            if (dto.ErrorRatePercent.HasValue) ep.ErrorRatePercent = Math.Clamp(dto.ErrorRatePercent.Value, 0, 100);

            return Results.Ok();
        });

        app.MapPost("/api/endpoints/{name}/instances", async (string name, InstancesUpdateDto dto, EndpointHost host) =>
        {
            var (ok, error) = await host.ScaleTo(name, dto.Instances);
            return ok ? Results.Ok() : Results.BadRequest(new { error });
        });

        app.MapGet("/api/flood", (FloodCoordinator flood) =>
        {
            var s = flood.Status;
            return Results.Ok(new FloodDto(s.Active, s.Kind, s.Endpoint, s.Sent, s.Target, s.Direct));
        });

        app.MapPost("/api/flood", (FloodRequestDto dto, FloodCoordinator flood) =>
            flood.TryStart(dto.Kind, dto.Count, dto.Rate, dto.Endpoint, dto.Direct, out var error)
                ? Results.Ok()
                : Results.BadRequest(new { error }));
    }
}
