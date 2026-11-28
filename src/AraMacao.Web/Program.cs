using System.Text.Json;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<AppStore>();
builder.Services.AddProblemDetails();
var app = builder.Build();
app.UseExceptionHandler();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/health", () => Results.Ok(new { status = "ok", application = "Ara Macao Soporte" }));
app.MapGet("/api/users", (AppStore db) => Results.Ok(db.Users));

app.MapGet("/api/clients", (AppStore db, string? search) =>
    Results.Ok(db.Clients.Where(x => string.IsNullOrWhiteSpace(search) ||
        x.Name.Contains(search, StringComparison.OrdinalIgnoreCase) || x.Contact.Contains(search, StringComparison.OrdinalIgnoreCase))));
app.MapPost("/api/clients", (ClientInput input, AppStore db) =>
{
    var error = ValidateRequired(input.Name, "El nombre es obligatorio") ?? ValidateRequired(input.Phone, "El teléfono es obligatorio");
    if (error is not null) return Results.BadRequest(new { error });
    var client = new Client(Guid.NewGuid(), input.Name!.Trim(), input.Address?.Trim() ?? "", input.Phone!.Trim());
    db.Clients.Add(client); db.Save();
    return Results.Created($"/api/clients/{client.Id}", client);
});
app.MapPut("/api/clients/{id:guid}", (Guid id, ClientInput input, AppStore db) =>
{
    var index = db.Clients.FindIndex(x => x.Id == id);
    if (index < 0) return Results.NotFound(new { error = "Cliente inexistente" });
    var error = ValidateRequired(input.Name, "El nombre es obligatorio") ?? ValidateRequired(input.Phone, "El teléfono es obligatorio");
    if (error is not null) return Results.BadRequest(new { error });
    db.Clients[index] = new Client(id, input.Name!.Trim(), input.Address?.Trim() ?? "", input.Phone!.Trim());
    db.Save();
    return Results.Ok(db.Clients[index]);
});
app.MapDelete("/api/clients/{id:guid}", (Guid id, AppStore db) =>
{
    var client = db.Clients.FirstOrDefault(x => x.Id == id);
    if (client is null) return Results.NotFound(new { error = "Cliente inexistente" });
    if (db.Orders.Any(x => x.ClientId == id && x.Status is not "Cancelado"))
        return Results.BadRequest(new { error = "No se puede eliminar un cliente con pedidos activos" });
    db.Clients.Remove(client); db.Save();
    return Results.NoContent();
});

app.MapGet("/api/variants", (AppStore db) => Results.Ok(db.Variants));
app.MapPost("/api/variants", (VariantInput input, AppStore db) =>
{
    if (string.IsNullOrWhiteSpace(input.Code) || string.IsNullOrWhiteSpace(input.Description) ||
        string.IsNullOrWhiteSpace(input.Size) || string.IsNullOrWhiteSpace(input.Color))
        return Results.BadRequest(new { error = "Código, descripción, talla y color son obligatorios" });
    if (input.Stock < 0 || input.Threshold < 0) return Results.BadRequest(new { error = "El stock y el umbral no pueden ser negativos" });
    if (db.Variants.Any(x => x.Code.Equals(input.Code.Trim(), StringComparison.OrdinalIgnoreCase)))
        return Results.Conflict(new { error = "Ya existe una variante con ese código" });
    var variant = new Variant(Guid.NewGuid(), input.Code.Trim(), input.Description.Trim(), input.Size.Trim(), input.Color.Trim(), input.Stock, input.Threshold, input.ProductId);
    db.Variants.Add(variant); db.Save();
    return Results.Created($"/api/variants/{variant.Id}", variant);
});
app.MapPut("/api/variants/{id:guid}", (Guid id, VariantInput input, HttpRequest request, AppStore db) =>
{
    var actor = Actor(request);
    var index = db.Variants.FindIndex(x => x.Id == id);
    if (index < 0) return Results.NotFound(new { error = "Variante inexistente" });
    if (string.IsNullOrWhiteSpace(input.Code) || string.IsNullOrWhiteSpace(input.Description) ||
        string.IsNullOrWhiteSpace(input.Size) || string.IsNullOrWhiteSpace(input.Color))
        return Results.BadRequest(new { error = "Código, descripción, talla y color son obligatorios" });
    if (input.Stock < 0 || input.Threshold < 0) return Results.BadRequest(new { error = "El stock y el umbral no pueden ser negativos" });
    if (db.Variants.Any(x => x.Id != id && x.Code.Equals(input.Code.Trim(), StringComparison.OrdinalIgnoreCase)))
        return Results.Conflict(new { error = "Ya existe una variante con ese código" });
    var previous = db.Variants[index];
    var updated = new Variant(id, input.Code.Trim(), input.Description.Trim(), input.Size.Trim(), input.Color.Trim(), input.Stock, input.Threshold, input.ProductId);
    db.Variants[index] = updated;
    if (previous.Stock != updated.Stock)
    {
        var delta = updated.Stock - previous.Stock;
        db.Movements.Add(new Movement(Guid.NewGuid(), id, null, "AJUSTE", delta, "Modificación de inventario", actor, DateTimeOffset.UtcNow));
    }
    db.Audit("variante", id.ToString(), "EDICION", "Datos y stock actualizados", actor); db.Save();
    return Results.Ok(updated);
});
app.MapDelete("/api/variants/{id:guid}", (Guid id, HttpRequest request, AppStore db) =>
{
    var actor = Actor(request);
    var variant = db.Variants.FirstOrDefault(x => x.Id == id);
    if (variant is null) return Results.NotFound(new { error = "Variante inexistente" });
    if (db.Orders.Any(o => o.Lines.Any(line => line.VariantId == id)))
        return Results.BadRequest(new { error = "No se puede eliminar una variante relacionada con pedidos" });
    db.Variants.Remove(variant);
    db.Audit("variante", id.ToString(), "ELIMINACION", $"Variante {variant.Code} eliminada", actor);
    db.Save();
    return Results.NoContent();
});

app.MapPost("/api/variants/{id:guid}/movements", (Guid id, MovementInput input, HttpRequest request, AppStore db) =>
{
    var actor = Actor(request);
    var variant = db.Variants.FirstOrDefault(x => x.Id == id);
    if (variant is null) return Results.NotFound(new { error = "Variante inexistente" });
    if (input.Delta == 0 || string.IsNullOrWhiteSpace(input.Reason)) return Results.BadRequest(new { error = "El movimiento debe tener delta y motivo" });
    if (input.Type is not ("ENTRADA" or "SALIDA" or "AJUSTE")) return Results.BadRequest(new { error = "Tipo de movimiento inválido" });
    if (input.Type == "ENTRADA" && input.Delta < 0 || input.Type == "SALIDA" && input.Delta > 0) return Results.BadRequest(new { error = "El delta no coincide con el tipo" });
    if (variant.Stock + input.Delta < 0) return Results.BadRequest(new { error = "Stock insuficiente" });
    variant.Stock += input.Delta;
    db.Movements.Add(new Movement(Guid.NewGuid(), variant.Id, null, input.Type, input.Delta, input.Reason.Trim(), actor, DateTimeOffset.UtcNow));
    db.Audit("variante", variant.Id.ToString(), "MOVIMIENTO", input.Reason.Trim(), actor); db.Save();
    return Results.Ok(variant);
});

app.MapGet("/api/orders", (AppStore db, string? status) => Results.Ok(db.Orders
    .Where(x => string.IsNullOrWhiteSpace(status) || x.Status.Equals(status, StringComparison.OrdinalIgnoreCase))
    .OrderByDescending(x => x.CreatedAt)
    .Select(x => db.OrderView(x))));
app.MapPost("/api/orders", (OrderInput input, HttpRequest request, AppStore db) =>
{
    var actor = Actor(request);
    if (!db.Clients.Any(x => x.Id == input.ClientId)) return Results.BadRequest(new { error = "Cliente inexistente" });
    if (input.Lines is null || input.Lines.Count == 0 || input.Lines.Any(x => x.Quantity <= 0)) return Results.BadRequest(new { error = "El pedido debe tener líneas con cantidad positiva" });
    var grouped = input.Lines.GroupBy(x => x.VariantId).Select(g => new OrderLine(g.Key, g.Sum(x => x.Quantity))).ToList();
    if (grouped.Any(x => !db.Variants.Any(v => v.Id == x.VariantId))) return Results.BadRequest(new { error = "Una variante del pedido no existe" });
    foreach (var line in grouped)
    {
        var variant = db.Variants.First(v => v.Id == line.VariantId);
        if (variant.Stock < line.Quantity) return Results.BadRequest(new { error = $"Stock insuficiente para {variant.Code}. Disponible: {variant.Stock}" });
    }
    var order = new Order(Guid.NewGuid(), input.ClientId, actor, "Registrado", DateTimeOffset.UtcNow, grouped);
    foreach (var line in grouped)
    {
        var variant = db.Variants.First(v => v.Id == line.VariantId);
        variant.Stock -= line.Quantity;
        db.Movements.Add(new Movement(Guid.NewGuid(), variant.Id, order.Id, "RESERVA", -line.Quantity, "Reserva por pedido", actor, DateTimeOffset.UtcNow));
    }
    db.Orders.Add(order); db.Events.Add(new OrderEvent(Guid.NewGuid(), order.Id, "ESTADO", null, "Registrado", actor, DateTimeOffset.UtcNow)); db.Save();
    return Results.Created($"/api/orders/{order.Id}", db.OrderView(order));
});

app.MapPut("/api/orders/{id:guid}", (Guid id, OrderInput input, HttpRequest request, AppStore db) =>
{
    var actor = Actor(request);
    var index = db.Orders.FindIndex(x => x.Id == id);
    if (index < 0) return Results.NotFound(new { error = "Pedido inexistente" });
    var current = db.Orders[index];
    if (current.Status is "Entregado" or "Cancelado") return Results.BadRequest(new { error = "El pedido ya está cerrado" });
    if (!db.Clients.Any(x => x.Id == input.ClientId)) return Results.BadRequest(new { error = "Cliente inexistente" });
    if (input.Lines is null || input.Lines.Count == 0 || input.Lines.Any(x => x.Quantity <= 0))
        return Results.BadRequest(new { error = "El pedido debe tener líneas con cantidad positiva" });
    var grouped = input.Lines.GroupBy(x => x.VariantId).Select(g => new OrderLine(g.Key, g.Sum(x => x.Quantity))).ToList();
    if (grouped.Any(x => !db.Variants.Any(v => v.Id == x.VariantId))) return Results.BadRequest(new { error = "Una variante del pedido no existe" });

    foreach (var line in current.Lines) db.Variants.First(v => v.Id == line.VariantId).Stock += line.Quantity;
    foreach (var line in grouped)
    {
        var variant = db.Variants.First(v => v.Id == line.VariantId);
        if (variant.Stock < line.Quantity)
        {
            foreach (var oldLine in current.Lines) db.Variants.First(v => v.Id == oldLine.VariantId).Stock -= oldLine.Quantity;
            return Results.BadRequest(new { error = $"Stock insuficiente para {variant.Code}. Disponible: {variant.Stock}" });
        }
    }
    foreach (var line in grouped)
    {
        var variant = db.Variants.First(v => v.Id == line.VariantId);
        variant.Stock -= line.Quantity;
        db.Movements.Add(new Movement(Guid.NewGuid(), variant.Id, id, "AJUSTE_PEDIDO", -line.Quantity, "Reserva por modificación de pedido", actor, DateTimeOffset.UtcNow));
    }
    var updated = current with { ClientId = input.ClientId, Lines = grouped };
    db.Orders[index] = updated;
    db.Events.Add(new OrderEvent(Guid.NewGuid(), id, "EDICION", current.ClientId.ToString(), input.ClientId.ToString(), actor, DateTimeOffset.UtcNow));
    db.Audit("pedido", id.ToString(), "EDICION", "Cliente y líneas actualizados", actor); db.Save();
    return Results.Ok(db.OrderView(updated));
});

app.MapDelete("/api/orders/{id:guid}", (Guid id, HttpRequest request, AppStore db) =>
{
    var actor = Actor(request);
    var index = db.Orders.FindIndex(x => x.Id == id);
    if (index < 0) return Results.NotFound(new { error = "Pedido inexistente" });
    var order = db.Orders[index];
    if (order.Status == "Entregado") return Results.BadRequest(new { error = "No se puede eliminar un pedido entregado" });
    if (order.Status == "Cancelado")
    {
        db.Orders.RemoveAt(index);
        db.Events.RemoveAll(x => x.OrderId == id);
        db.Movements.RemoveAll(x => x.OrderId == id);
        db.Audit("pedido", id.ToString(), "ELIMINACION", "Pedido cancelado eliminado definitivamente", actor);
        db.Save();
        return Results.NoContent();
    }
    foreach (var line in order.Lines)
    {
        var variant = db.Variants.First(v => v.Id == line.VariantId);
        variant.Stock += line.Quantity;
        db.Movements.Add(new Movement(Guid.NewGuid(), variant.Id, id, "DEVOLUCION", line.Quantity, "Eliminación de pedido", actor, DateTimeOffset.UtcNow));
    }
    var cancelled = order with { Status = "Cancelado" };
    db.Orders[index] = cancelled;
    db.Events.Add(new OrderEvent(Guid.NewGuid(), id, "ESTADO", order.Status, "Cancelado", actor, DateTimeOffset.UtcNow));
    db.Audit("pedido", id.ToString(), "ELIMINACION", "Pedido cancelado y stock devuelto", actor); db.Save();
    return Results.NoContent();
});

app.MapPost("/api/orders/{id:guid}/status", (Guid id, StatusInput input, HttpRequest request, AppStore db) =>
{
    var actor = Actor(request); var order = db.Orders.FirstOrDefault(x => x.Id == id);
    if (order is null) return Results.NotFound(new { error = "Pedido inexistente" });
    var allowed = new[] { "Registrado", "En espera", "En confección", "Listo", "Cancelado" };
    if (!allowed.Contains(input.Status)) return Results.BadRequest(new { error = "Estado inválido" });
    if (order.Status is "Entregado" or "Cancelado") return Results.BadRequest(new { error = "El pedido ya está cerrado" });
    var previous = order.Status;
    if (input.Status == "Cancelado" && previous != "Cancelado")
    {
        foreach (var line in order.Lines)
        {
            var variant = db.Variants.First(v => v.Id == line.VariantId);
            variant.Stock += line.Quantity;
            db.Movements.Add(new Movement(Guid.NewGuid(), variant.Id, order.Id, "DEVOLUCION", line.Quantity, "Cancelación de pedido", actor, DateTimeOffset.UtcNow));
        }
    }
    order.Status = input.Status;
    db.Events.Add(new OrderEvent(Guid.NewGuid(), order.Id, "ESTADO", previous, input.Status, actor, DateTimeOffset.UtcNow));
    db.Audit("pedido", order.Id.ToString(), "ESTADO", $"{previous} -> {input.Status}", actor); db.Save();
    return Results.Ok(db.OrderView(order));
});

app.MapPost("/api/orders/{id:guid}/deliver", (Guid id, HttpRequest request, AppStore db) =>
{
    var actor = Actor(request); var order = db.Orders.FirstOrDefault(x => x.Id == id);
    if (order is null) return Results.NotFound(new { error = "Pedido inexistente" });
    if (order.ResponsibleId != actor) return Results.Json(new { error = "Solo el responsable asignado puede entregar el pedido" }, statusCode: 403);
    if (order.Status != "Listo") return Results.BadRequest(new { error = "El pedido debe estar en estado Listo" });
    order.Status = "Entregado"; db.Events.Add(new OrderEvent(Guid.NewGuid(), order.Id, "ESTADO", "Listo", "Entregado", actor, DateTimeOffset.UtcNow));
    db.Audit("pedido", order.Id.ToString(), "ENTREGA", "Listo -> Entregado; stock reservado al registrar", actor); db.Save();
    return Results.Ok(db.OrderView(order));
});

app.MapGet("/api/dashboard", (AppStore db) => Results.Ok(new
{
    clients = db.Clients.Count,
    variants = db.Variants.Count,
    lowStock = db.Variants.Count(x => x.Stock <= x.Threshold),
    pendingOrders = db.Orders.Count(x => x.Status is not ("Entregado" or "Cancelado")),
    deliveredOrders = db.Orders.Count(x => x.Status == "Entregado")
}));
app.MapGet("/api/audit", (AppStore db) => Results.Ok(db.Audits.OrderByDescending(x => x.Date).Take(100)));
app.MapPost("/api/orders/{id:guid}/assign", (Guid id, AssignmentInput input, HttpRequest request, AppStore db) =>
{
    var order = db.Orders.FirstOrDefault(o => o.Id == id);
    if (order is null) return Results.NotFound(new { error = "Pedido inexistente" });
    if (order.Status is "Entregado" or "Cancelado") return Results.BadRequest(new { error = "Pedido cerrado" });
    if (!db.Users.Any(u => u.Id == input.ResponsibleId)) return Results.BadRequest(new { error = "Responsable inexistente" });
    var actor = Actor(request); var before = order.ResponsibleId;
    if (before != actor) return Results.Json(new { error = "Solo el responsable actual puede reasignar" }, statusCode: 403);
    db.Orders[db.Orders.IndexOf(order)] = order with { ResponsibleId = input.ResponsibleId };
    db.Events.Add(new OrderEvent(Guid.NewGuid(), id, "ASIGNACION", before, input.ResponsibleId, actor, DateTimeOffset.UtcNow));
    db.Audit("pedido", id.ToString(), "ASIGNACION", $"{before} -> {input.ResponsibleId}", actor); db.Save();
    return Results.Ok(new { success = true });
});
app.MapGet("/api/events", (AppStore db) => Results.Ok(db.Events.OrderByDescending(x => x.Date)));
app.MapGet("/api/movements", (AppStore db) => Results.Ok(db.Movements.OrderByDescending(x => x.Date)));
app.Run();

static string Actor(HttpRequest request) => request.Headers.TryGetValue("X-User", out var value) && !string.IsNullOrWhiteSpace(value) ? value.ToString() : "ADM";
static string? ValidateRequired(string? value, string message) => string.IsNullOrWhiteSpace(value) ? message : null;

public sealed class AppStore
{
    private readonly object sync = new();
    private readonly string file = Path.Combine(AppContext.BaseDirectory, "data.json");
    public List<User> Users { get; set; } = [new("ADM", "Administrador")];
    public List<Client> Clients { get; set; } = [];
    public List<Variant> Variants { get; set; } = [];
    public List<Order> Orders { get; set; } = [];
    public List<Movement> Movements { get; set; } = [];
    public List<OrderEvent> Events { get; set; } = [];
    public List<Audit> Audits { get; set; } = [];
    private readonly JsonSerializerOptions options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    public AppStore()
    {
        if (File.Exists(file)) try { var saved = JsonSerializer.Deserialize<AppStoreData>(File.ReadAllText(file), options); if (saved is not null) { Clients = saved.Clients; Variants = saved.Variants; Orders = saved.Orders; Movements = saved.Movements; Events = saved.Events; Audits = saved.Audits; } } catch { }
        Users = [new("ADM", "Administrador")];
        var demoIds = Clients.Where(x => x.Name.Equals("Cliente demo", StringComparison.OrdinalIgnoreCase)).Select(x => x.Id).ToHashSet();
        if (demoIds.Count > 0)
        {
            var demoOrderIds = Orders.Where(x => demoIds.Contains(x.ClientId)).Select(x => x.Id).ToHashSet();
            Clients.RemoveAll(x => demoIds.Contains(x.Id));
            Orders.RemoveAll(x => demoOrderIds.Contains(x.Id));
            Movements.RemoveAll(x => x.OrderId.HasValue && demoOrderIds.Contains(x.OrderId.Value));
            Events.RemoveAll(x => demoOrderIds.Contains(x.OrderId));
            Audits.RemoveAll(x => x.Entity == "pedido" && demoOrderIds.Any(id => id.ToString() == x.Key));
            Save();
        }
        if (Variants.Count == 0) { Variants.Add(new Variant(Guid.NewGuid(), "CAM-AZ-M", "Camisa", "M", "Azul", 8, 3, null)); Save(); }
    }
    public void Save() { lock (sync) File.WriteAllText(file, JsonSerializer.Serialize(new AppStoreData(Clients, Variants, Orders, Movements, Events, Audits), options)); }
    public void Audit(string entity, string key, string operation, string changes, string actor) => Audits.Add(new Audit(Guid.NewGuid(), entity, key, operation, changes, actor, DateTimeOffset.UtcNow));
    public object OrderView(Order order) => new { order.Id, order.ClientId, client = Clients.FirstOrDefault(c => c.Id == order.ClientId)?.Name, order.ResponsibleId, order.Status, order.CreatedAt, lines = order.Lines.Select(l => new { l.VariantId, variant = Variants.FirstOrDefault(v => v.Id == l.VariantId)?.Code, l.Quantity }) };
}

public record AppStoreData(List<Client> Clients, List<Variant> Variants, List<Order> Orders, List<Movement> Movements, List<OrderEvent> Events, List<Audit> Audits);
public record User(string Id, string Name);
public record Client(Guid Id, string Name, string Address, string Phone)
{
    public string Contact => Phone;
}
public sealed class Variant
{
    public Variant(Guid id, string code, string description, string size, string color, int stock, int threshold, int? productId) => (Id, Code, Description, Size, Color, Stock, Threshold, ProductId) = (id, code, description, size, color, stock, threshold, productId);
    public Guid Id { get; }
    public string Code { get; }
    public string Description { get; }
    public string Size { get; }
    public string Color { get; }
    public int Stock { get; set; }
    public int Threshold { get; }
    public int? ProductId { get; set; }
}
public record Order(Guid Id, Guid ClientId, string ResponsibleId, string Status, DateTimeOffset CreatedAt, List<OrderLine> Lines) { public string Status { get; set; } = Status; }
public record OrderLine(Guid VariantId, int Quantity);
public record Movement(Guid Id, Guid VariantId, Guid? OrderId, string Type, int Delta, string Reason, string AuthorId, DateTimeOffset Date);
public record OrderEvent(Guid Id, Guid OrderId, string Type, string? Before, string After, string AuthorId, DateTimeOffset Date);
public record Audit(Guid Id, string Entity, string Key, string Operation, string Changes, string AuthorId, DateTimeOffset Date);
public record ClientInput(string? Name, string? Address, string? Phone);
public record VariantInput(string? Code, string? Description, string? Size, string? Color, int Stock, int Threshold, int? ProductId);
public record MovementInput(string Type, int Delta, string Reason);
public record OrderInput(Guid ClientId, List<OrderLineInput>? Lines);
public record OrderLineInput(Guid VariantId, int Quantity);
public record StatusInput(string Status);

public record AssignmentInput(string ResponsibleId);
