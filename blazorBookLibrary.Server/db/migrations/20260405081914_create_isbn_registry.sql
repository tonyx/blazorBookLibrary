-- migrate:up
CREATE TABLE public.events_01_IsbnRegistry (
    id integer NOT NULL,
    aggregate_id uuid NOT NULL,
    event text NOT NULL,
    published boolean NOT NULL DEFAULT false,
    "timestamp" timestamp without time zone NOT NULL,
    distance_from_latest_snapshot integer,
    md text,
    correlation_id uuid DEFAULT NULL,
    causation_id uuid DEFAULT NULL
);

ALTER TABLE public.events_01_IsbnRegistry ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.events_01_IsbnRegistry_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

CREATE SEQUENCE public.snapshots_01_IsbnRegistry_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;

CREATE TABLE public.snapshots_01_IsbnRegistry (
    id integer DEFAULT nextval('public.snapshots_01_IsbnRegistry_id_seq'::regclass) NOT NULL,
    snapshot text NOT NULL,
    event_id integer,
    aggregate_id uuid NOT NULL,
    "timestamp" timestamp without time zone NOT NULL,
    is_deleted boolean NOT NULL DEFAULT false
);

ALTER TABLE ONLY public.events_01_IsbnRegistry
    ADD CONSTRAINT events_IsbnRegistry_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.snapshots_01_IsbnRegistry
    ADD CONSTRAINT snapshots_IsbnRegistry_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.snapshots_01_IsbnRegistry
    ADD CONSTRAINT event_01_IsbnRegistry_fk FOREIGN KEY (event_id) REFERENCES public.events_01_IsbnRegistry (id) MATCH FULL ON DELETE CASCADE;

CREATE SEQUENCE public.aggregate_events_01_IsbnRegistry_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;

CREATE TABLE public.aggregate_events_01_IsbnRegistry (
    id integer DEFAULT nextval('public.aggregate_events_01_IsbnRegistry_id_seq') NOT NULL,
    aggregate_id uuid NOT NULL,
    event_id integer UNIQUE
);

ALTER TABLE ONLY public.aggregate_events_01_IsbnRegistry
    ADD CONSTRAINT aggregate_events_01_IsbnRegistry_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.aggregate_events_01_IsbnRegistry
    ADD CONSTRAINT aggregate_events_01_IsbnRegistry_fk FOREIGN KEY (event_id) REFERENCES public.events_01_IsbnRegistry (id) MATCH FULL ON DELETE CASCADE;

CREATE INDEX ix_01_events_IsbnRegistry_id ON public.events_01_IsbnRegistry(aggregate_id);
CREATE INDEX ix_01_aggregate_events_IsbnRegistry_id ON public.aggregate_events_01_IsbnRegistry(aggregate_id);
CREATE INDEX ix_01_snapshot_IsbnRegistry_id ON public.snapshots_01_IsbnRegistry(aggregate_id);
CREATE INDEX ix_01_snapshot_IsbnRegistry_aggregate_id_and_id ON public.snapshots_01_IsbnRegistry(aggregate_id, id DESC);
CREATE INDEX ix_01_snapshot_IsbnRegistry_event_id ON public.snapshots_01_IsbnRegistry(event_id);
CREATE INDEX ix_01_events_IsbnRegistry_timestamp ON public.events_01_IsbnRegistry("timestamp");
CREATE INDEX ix_01_snapshots_IsbnRegistry_timestamp ON public.snapshots_01_IsbnRegistry("timestamp");
CREATE INDEX ix_01_events_IsbnRegistry_correlation_id ON public.events_01_IsbnRegistry(correlation_id) WHERE correlation_id IS NOT NULL;
CREATE INDEX ix_01_events_IsbnRegistry_causation_id ON public.events_01_IsbnRegistry(causation_id) WHERE causation_id IS NOT NULL;

CREATE OR REPLACE FUNCTION insert_md_01_IsbnRegistry_event_and_return_id(
    IN event_in text,
    IN aggregate_id uuid,
    IN distance_from_latest_snapshot int,
    IN md text,
    IN correlation_id uuid DEFAULT NULL,
    IN causation_id uuid DEFAULT NULL
)
RETURNS int
LANGUAGE plpgsql
AS $$
DECLARE
    inserted_id integer;
BEGIN
    INSERT INTO events_01_IsbnRegistry(event, aggregate_id, distance_from_latest_snapshot, timestamp, md, correlation_id, causation_id)
    VALUES(event_in, aggregate_id, distance_from_latest_snapshot, now(), md, correlation_id, causation_id)
    RETURNING id INTO inserted_id;
    RETURN inserted_id;
END;
$$;

CREATE OR REPLACE FUNCTION insert_md_01_IsbnRegistry_aggregate_event_and_return_id_opt_lock(
    IN event_in text,
    IN aggregate_id uuid,
    IN distance_from_latest_snapshot int,
    IN md text,
    IN last_event_id int,
    IN correlation_id uuid DEFAULT NULL,
    IN causation_id uuid DEFAULT NULL
)
RETURNS int
LANGUAGE plpgsql
AS $$
DECLARE
    inserted_id integer;
    event_id integer;
    found_last_event_id integer;
BEGIN
    SELECT id INTO found_last_event_id
    FROM events_01_IsbnRegistry
    WHERE events_01_IsbnRegistry.aggregate_id = insert_md_01_IsbnRegistry_aggregate_event_and_return_id_opt_lock.aggregate_id
    ORDER BY id DESC LIMIT 1;

    IF last_event_id = 0 THEN
        IF found_last_event_id IS NOT NULL THEN
            RAISE EXCEPTION 'Optimistic locking check failed: expected no previous events, but found event %', found_last_event_id;
        END IF;
    ELSIF last_event_id > 0 THEN
        IF found_last_event_id IS NULL OR found_last_event_id <> last_event_id THEN
            RAISE EXCEPTION 'Optimistic locking check failed: expected last event id %, but found %', last_event_id, found_last_event_id;
        END IF;
    END IF;

    event_id := insert_md_01_IsbnRegistry_event_and_return_id(event_in, aggregate_id, distance_from_latest_snapshot, md, correlation_id, causation_id);

    INSERT INTO aggregate_events_01_IsbnRegistry(aggregate_id, event_id)
    VALUES(aggregate_id, event_id) RETURNING id INTO inserted_id;
    RETURN event_id;
END;
$$;

CREATE OR REPLACE FUNCTION insert_md_01_IsbnRegistry_aggregate_event_and_return_id_opt_lock2(
    IN event_in text,
    IN aggregate_id uuid,
    IN distance_from_latest_snapshot int,
    IN md text,
    IN last_event_id int,
    IN extra_stream_names text[],
    IN extra_event_ids int[],
    IN extra_aggregate_ids uuid[],
    IN correlation_id uuid DEFAULT NULL,
    IN causation_id uuid DEFAULT NULL
)
RETURNS int
LANGUAGE plpgsql
AS $$
DECLARE
    inserted_id integer;
    event_id integer;
BEGIN
    PERFORM check_last_event_id_opt_lock('events_01_isbnregistry', aggregate_id, last_event_id);

    IF extra_stream_names IS NOT NULL THEN
        FOR i IN 1..cardinality(extra_stream_names) LOOP
            PERFORM check_last_event_id_opt_lock(extra_stream_names[i], extra_aggregate_ids[i], extra_event_ids[i]);
        END LOOP;
    END IF;

    event_id := insert_md_01_IsbnRegistry_event_and_return_id(event_in, aggregate_id, distance_from_latest_snapshot, md, correlation_id, causation_id);

    INSERT INTO aggregate_events_01_IsbnRegistry(aggregate_id, event_id)
    VALUES(aggregate_id, event_id) RETURNING id INTO inserted_id;
    RETURN event_id;
END;
$$;

CREATE OR REPLACE FUNCTION patch_event_noop_and_purge_snapshots_01_IsbnRegistry(
    IN target_aggregate_id uuid,
    IN target_event_id int,
    IN noop_payload text
)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    UPDATE events_01_IsbnRegistry
    SET event = noop_payload
    WHERE aggregate_id = target_aggregate_id AND id = target_event_id;

    DELETE FROM snapshots_01_IsbnRegistry
    WHERE aggregate_id = target_aggregate_id AND (event_id >= target_event_id OR event_id IS NULL);
END;
$$;

-- migrate:down
