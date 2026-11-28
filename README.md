# Ara Macao · Soporte

Aplicación web funcional para gestionar clientes, variantes de inventario, pedidos y entregas. El repositorio conserva el esquema PostgreSQL (`database/001_schema.sql`) como referencia de producción y añade una demo ejecutable sin dependencias externas.

## Ejecutar localmente

Requiere .NET SDK 10. Desde la raíz del repositorio:

```bash
dotnet run --project src/AraMacao.Web
```

Abrir la URL que muestra el terminal. La aplicación carga datos demo automáticamente y guarda los cambios en `data.json` dentro de la carpeta de ejecución. Para reiniciar la demo, detener la aplicación y borrar ese archivo.

## Funcionalidades

- Panel con pedidos abiertos, alertas de stock, clientes y entregas.
- Alta y consulta de clientes.
- Alta de variantes con stock y umbral de alerta.
- Registro de pedidos con líneas de producto.
- Cambio de pedido a `Listo` y entrega transaccional a nivel de servicio: valida responsable, estado, stock y descuenta inventario una sola vez.
- Movimientos de inventario y auditoría de cambios mediante API.
- Selector de responsables demo (`R01` y `R02`) para probar la autorización de entregas.

## API principal

- `GET /api/health`
- `GET|POST /api/clients`
- `GET|POST /api/variants`
- `POST /api/variants/{id}/movements`
- `GET|POST /api/orders`
- `POST /api/orders/{id}/status`
- `POST /api/orders/{id}/deliver`
- `GET /api/dashboard`
- `GET /api/audit`

La identidad demo se envía en la cabecera `X-User`. En producción debe reemplazarse por ASP.NET Identity y autorización real, y el almacén JSON por PostgreSQL con el esquema incluido.

## Validación existente

- `python scripts/verificar.py` valida trazabilidad, diagramas y esquema.
- Las pruebas SQL requieren PostgreSQL y deben ejecutarse en este orden: `tests/fixture_identity.sql`, `database/001_schema.sql`, `tests/entrega.sql`.
