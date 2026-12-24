# BusOwl feed verification

Status: **Provider integration implemented; production provider availability is not guaranteed**

Provider feasibility checks were performed against the public TfL Unified API and authenticated BODS SIRI-VM on 2026-12-20. The credential was used transiently and is not recorded here.

## TfL route catalogue

The TfL route-sequence API returns direction-specific ordered stops and line geometry for London bus routes:

```text
GET https://api.tfl.gov.uk/Line/{routeId}/Route/Sequence/{direction}
```

The implementation searches only bus services, validates route IDs, parses each direction independently, and requires usable stops and geometry. Route search and route details are cached server-side for five minutes and one hour respectively.

TfL arrival responses contain prediction metadata such as vehicle IDs, direction, trip, stop, destination and expected arrival time. They are not treated as a reliable source of vehicle GPS coordinates.

## BODS SIRI-VM

The backend requests the London operator feed using a bounded London search area and the TfL operator reference:

```text
GET https://data.bus-data.dft.gov.uk/api/v1/datafeed/
    ?boundingBox=51.3,51.6,-0.2,0.3
    &operatorRef=TFLO
    &api_key=<server-side-secret>
```

The API key is read from server configuration (`Bods:ApiKey` locally, `Bods__ApiKey` in the container). It is not sent to or embedded in the browser client.

The SIRI-VM parser accepts TfL vehicle activities with a published route name, vehicle ID, valid coordinates and recorded timestamp. It prohibits DTD processing and applies response/document size limits. Tests use sanitized static XML and do not call live transport APIs.

## Position and direction handling

- BODS coordinates and timestamps are the source of live vehicle positions; TfL arrival predictions are kept separate.
- The service refreshes a shared in-process snapshot at most once per 15-second interval while requests are active.
- Positions older than one minute are marked stale and retained until older than three minutes. Records over 30 seconds in the future are discarded.
- The selected TfL route's terminal stop reference and destination name are used conservatively to determine the route variant. Numeric BODS `DirectionRef` is provider metadata and is not mapped directly to inbound/outbound.
- Conflicting or ambiguous direction evidence is omitted instead of guessed.
- A route may have no live vehicles in a given snapshot; no simulated positions are generated.

The implementation and verification history is in [`progress.md`](progress.md). Production ingress, credentials, provider availability and live route coverage must be verified in the target deployment environment.
