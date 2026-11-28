-- PostgreSQL 18. Después de migrar Identity.
CREATE SCHEMA app;
CREATE TABLE app.cliente(id uuid PRIMARY KEY,nombre varchar(120) NOT NULL,contacto varchar(160) NOT NULL);
CREATE TABLE app.variante(id uuid PRIMARY KEY,codigo varchar(40) UNIQUE NOT NULL,descripcion varchar(160) NOT NULL,
 talla varchar(20) NOT NULL,color varchar(40) NOT NULL,saldo integer NOT NULL DEFAULT 0 CHECK(saldo>=0),umbral integer CHECK(umbral>=0));
CREATE TABLE app.pedido(id uuid PRIMARY KEY,cliente_id uuid NOT NULL REFERENCES app.cliente(id),
 responsable_id text NOT NULL REFERENCES public."AspNetUsers"("Id"),
 estado varchar(20) NOT NULL CHECK(estado IN ('Registrado','En espera','En confección','Listo','Entregado','Cancelado')),
 fecha_registro timestamptz NOT NULL DEFAULT now());
CREATE TABLE app.detalle_pedido(pedido_id uuid REFERENCES app.pedido(id),variante_id uuid REFERENCES app.variante(id),
 cantidad integer NOT NULL CHECK(cantidad>0),PRIMARY KEY(pedido_id,variante_id));
CREATE TABLE app.movimiento(id uuid PRIMARY KEY DEFAULT gen_random_uuid(),variante_id uuid NOT NULL REFERENCES app.variante(id),
 pedido_id uuid REFERENCES app.pedido(id),tipo varchar(20) NOT NULL CHECK(tipo IN ('ENTRADA','SALIDA','AJUSTE','ENTREGA')),
 delta integer NOT NULL CHECK(delta<>0),motivo text NOT NULL CHECK(length(trim(motivo))>0),
 autora_id text NOT NULL REFERENCES public."AspNetUsers"("Id"),fecha timestamptz NOT NULL DEFAULT now(),
 CHECK((tipo='ENTRADA' AND delta>0) OR (tipo IN ('SALIDA','ENTREGA') AND delta<0) OR tipo='AJUSTE'),
 CHECK((tipo='ENTREGA' AND pedido_id IS NOT NULL) OR (tipo<>'ENTREGA' AND pedido_id IS NULL)));
CREATE UNIQUE INDEX ux_entrega_linea ON app.movimiento(pedido_id,variante_id) WHERE tipo='ENTREGA';
CREATE TABLE app.evento_pedido(id uuid PRIMARY KEY DEFAULT gen_random_uuid(),pedido_id uuid NOT NULL REFERENCES app.pedido(id),
 tipo varchar(30) NOT NULL,antes text,despues text NOT NULL,motivo text,
 autora_id text NOT NULL REFERENCES public."AspNetUsers"("Id"),fecha timestamptz NOT NULL DEFAULT now());
CREATE TABLE app.auditoria(id uuid PRIMARY KEY DEFAULT gen_random_uuid(),entidad text NOT NULL,clave text NOT NULL,
 operacion text NOT NULL,cambios jsonb NOT NULL,autora_id text NOT NULL REFERENCES public."AspNetUsers"("Id"),fecha timestamptz NOT NULL DEFAULT now());
CREATE INDEX ix_pedido_filtros ON app.pedido(responsable_id,estado,fecha_registro DESC);
CREATE INDEX ix_mov_var_fecha ON app.movimiento(variante_id,fecha DESC);
CREATE INDEX ix_evento_pedido ON app.evento_pedido(pedido_id,fecha);
CREATE INDEX ix_aud_fecha ON app.auditoria(fecha DESC);
CREATE FUNCTION app.entregar(p_id uuid,p_actor text) RETURNS void LANGUAGE plpgsql AS $$
DECLARE p app.pedido%ROWTYPE;d record;
BEGIN
 SELECT * INTO p FROM app.pedido WHERE id=p_id FOR UPDATE;
 IF NOT FOUND THEN RAISE EXCEPTION 'Pedido inexistente';END IF;
 IF p.responsable_id<>p_actor THEN RAISE EXCEPTION 'No autorizado';END IF;
 IF p.estado<>'Listo' THEN RAISE EXCEPTION 'Estado incompatible';END IF;
 IF NOT EXISTS(SELECT 1 FROM app.detalle_pedido WHERE pedido_id=p_id) THEN RAISE EXCEPTION 'Pedido sin líneas';END IF;
 PERFORM v.id FROM app.variante v JOIN app.detalle_pedido dp ON dp.variante_id=v.id
 WHERE dp.pedido_id=p_id ORDER BY v.id FOR UPDATE OF v;
 FOR d IN SELECT dp.variante_id,dp.cantidad,v.saldo FROM app.detalle_pedido dp
 JOIN app.variante v ON v.id=dp.variante_id WHERE dp.pedido_id=p_id LOOP
  IF d.saldo<d.cantidad THEN RAISE EXCEPTION 'Stock insuficiente';END IF;
 END LOOP;
 FOR d IN SELECT * FROM app.detalle_pedido WHERE pedido_id=p_id LOOP
  UPDATE app.variante SET saldo=saldo-d.cantidad WHERE id=d.variante_id;
  INSERT INTO app.movimiento(variante_id,pedido_id,tipo,delta,motivo,autora_id)
  VALUES(d.variante_id,p_id,'ENTREGA',-d.cantidad,'Entrega de pedido',p_actor);
 END LOOP;
 UPDATE app.pedido SET estado='Entregado' WHERE id=p_id;
 INSERT INTO app.evento_pedido(pedido_id,tipo,antes,despues,autora_id) VALUES(p_id,'ESTADO','Listo','Entregado',p_actor);
 INSERT INTO app.auditoria(entidad,clave,operacion,cambios,autora_id)
 VALUES('pedido',p_id::text,'ENTREGA',jsonb_build_object('antes','Listo','despues','Entregado'),p_actor);
END $$;
-- App role: sin UPDATE/DELETE en movimiento, evento_pedido o auditoria.
-- La capa de aplicación comprueba cuenta activa, rol y antiforgery.
