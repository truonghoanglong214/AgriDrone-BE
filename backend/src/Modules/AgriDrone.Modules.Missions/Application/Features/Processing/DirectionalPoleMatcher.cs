using AgriDrone.Modules.Missions.Application.Abstractions.Processing;

namespace AgriDrone.Modules.Missions.Application.Features.Processing;

/// <summary>
/// Matches disease detections to orchard poles using straight flight leg segmentation
/// (with Arm/Disarm time-gap splitting and wind-wobble smoothing), optional Blackbox
/// telemetry position interpolation, camera mount offset compensation, directional
/// corridor filtering, and monotonic row progress.
/// </summary>
internal static class DirectionalPoleMatcher
{
    private const double EarthRadiusMeters = 6_371_000.0;
    private const double MetersPerDegLat = 111_320.0;
    private const double MaxTelemetryGapSeconds = 5.0;
    private const double BearingWindowDistanceMeters = 2.0;
    private const double MinBearingSpanMeters = 1.5;
    private const double MinLegDurationSeconds = 2.0;
    private const double MinLegLengthMeters = 2.0;
    private const double MergeMaxGapSeconds = 4.0;
    private const double MergeMaxLateralDeviationMeters = 2.0;
    private const double LegEdgeTrimSeconds = 1.0;
    private const double TurnMarginSeconds = 1.5;
    private const double SessionEdgeMarginSeconds = 6.0;
    private const double TelemetryPositionMaxGapSeconds = 6.5;
    private const double HeadingSmoothWindowSeconds = 1.0;

    internal sealed record FlightLeg(
        int LegIndex,
        DateTimeOffset StartTime,
        DateTimeOffset EndTime,
        double StartLat,
        double StartLon,
        double EndLat,
        double EndLon,
        double BearingDeg,
        double LengthMeters,
        bool StartsAtSessionEdge = false,
        bool EndsAtSessionEdge = false)
    {
        public double DurationSeconds => Math.Max(0.0, (EndTime - StartTime).TotalSeconds);
    }

    internal sealed record DirectionalMatchMetadata(
        bool DirectionalApplied,
        int? LegIndex,
        string? PositionSource,
        double? HeadingDeg,
        double? CameraLookDeg,
        double? OffsetMeters,
        double? CompensatedLat,
        double? CompensatedLon,
        double? AlongTrackMeters,
        double? CrossTrackMeters,
        double? RowProgressTime,
        double? RowProgressPole,
        string? SkipReason,
        double? TimeOffsetSeconds = null);

    internal sealed record DirectionalMatchResult(
        MissionDiseaseJobProcessor.PoleMatchOutcome Outcome,
        DirectionalMatchMetadata Metadata);

    public static IReadOnlyList<FlightLeg> BuildFlightLegs(
        IReadOnlyList<TelemetryHeadingPoint> telemetry,
        double turnAngleThresholdDeg)
    {
        if (telemetry.Count < 2)
        {
            return [];
        }

        // 1. Split into continuous flight sessions whenever there is a pause/Arm-Disarm gap > 5s.
        var sessions = new List<List<TelemetryHeadingPoint>>();
        var currentSession = new List<TelemetryHeadingPoint> { telemetry[0] };
        for (var i = 1; i < telemetry.Count; i++)
        {
            var gapSeconds = (telemetry[i].RecordedAt - currentSession[^1].RecordedAt).TotalSeconds;
            if (gapSeconds > MaxTelemetryGapSeconds)
            {
                sessions.Add(currentSession);
                currentSession = [telemetry[i]];
            }
            else
            {
                currentSession.Add(telemetry[i]);
            }
        }

        sessions.Add(currentSession);

        var legs = new List<FlightLeg>();

        foreach (var session in sessions)
        {
            if (session.Count < 2)
            {
                continue;
            }

            // 2. Compute smoothed track bearing using a +/-2.0m spatial window to reject wind yaw spikes.
            var bearings = new List<(int SessionIndex, double BearingDeg)>(session.Count);
            for (var i = 0; i < session.Count; i++)
            {
                var backIdx = i;
                for (var k = i - 1; k >= 0; k--)
                {
                    if (CalculateHaversineMeters(session[k].Latitude, session[k].Longitude, session[i].Latitude, session[i].Longitude) >= BearingWindowDistanceMeters)
                    {
                        backIdx = k;
                        break;
                    }
                }

                var fwdIdx = i;
                for (var k = i + 1; k < session.Count; k++)
                {
                    if (CalculateHaversineMeters(session[i].Latitude, session[i].Longitude, session[k].Latitude, session[k].Longitude) >= BearingWindowDistanceMeters)
                    {
                        fwdIdx = k;
                        break;
                    }
                }

                var spanM = CalculateHaversineMeters(
                    session[backIdx].Latitude,
                    session[backIdx].Longitude,
                    session[fwdIdx].Latitude,
                    session[fwdIdx].Longitude);

                if (spanM >= MinBearingSpanMeters)
                {
                    var trackBearing = CalculateBearingDeg(
                        session[backIdx].Latitude,
                        session[backIdx].Longitude,
                        session[fwdIdx].Latitude,
                        session[fwdIdx].Longitude);
                    bearings.Add((i, trackBearing));
                }
            }

            if (bearings.Count < 2)
            {
                continue;
            }

            // 3. Segment continuous straight runs where smoothed track bearing stays within threshold.
            var rawLegs = new List<(int StartIdx, int EndIdx, double BearingDeg)>();
            var segStart = 0;
            var runningBearing = bearings[0].BearingDeg;

            for (var k = 1; k <= bearings.Count; k++)
            {
                var flush = k == bearings.Count;
                if (!flush)
                {
                    var diff = Math.Abs(ShortestAngleDiffDeg(runningBearing, bearings[k].BearingDeg));
                    if (diff > turnAngleThresholdDeg)
                    {
                        flush = true;
                    }
                    else
                    {
                        runningBearing = NormalizeAngleDeg(
                            runningBearing + ShortestAngleDiffDeg(runningBearing, bearings[k].BearingDeg) * 0.15);
                    }
                }

                if (!flush)
                {
                    continue;
                }

                var endK = k - 1;
                if (endK > segStart)
                {
                    var i0 = bearings[segStart].SessionIndex;
                    var i1 = bearings[endK].SessionIndex;
                    var first = session[i0];
                    var last = session[i1];
                    var duration = (last.RecordedAt - first.RecordedAt).TotalSeconds;
                    var lengthM = CalculateHaversineMeters(first.Latitude, first.Longitude, last.Latitude, last.Longitude);

                    if (duration >= MinLegDurationSeconds && lengthM >= MinLegLengthMeters)
                    {
                        var legBearing = CalculateBearingDeg(first.Latitude, first.Longitude, last.Latitude, last.Longitude);
                        rawLegs.Add((i0, i1, legBearing));
                    }
                }

                if (k < bearings.Count)
                {
                    segStart = k;
                    runningBearing = bearings[k].BearingDeg;
                }
            }

            // 4. Merge adjacent raw legs within the same session if separated by a brief wobble (<= 4s) along the same line.
            var merged = new List<(int StartIdx, int EndIdx, double BearingDeg)>();
            foreach (var raw in rawLegs)
            {
                if (merged.Count > 0)
                {
                    var prev = merged[^1];
                    var gapS = (session[raw.StartIdx].RecordedAt - session[prev.EndIdx].RecordedAt).TotalSeconds;
                    var bearingDiff = Math.Abs(ShortestAngleDiffDeg(prev.BearingDeg, raw.BearingDeg));
                    if (gapS <= MergeMaxGapSeconds && bearingDiff <= turnAngleThresholdDeg)
                    {
                        var p0 = session[prev.StartIdx];
                        var p1 = session[raw.EndIdx];
                        var combBearing = CalculateBearingDeg(p0.Latitude, p0.Longitude, p1.Latitude, p1.Longitude);
                        var rad = combBearing * Math.PI / 180.0;
                        var crossN = -Math.Sin(rad);
                        var crossE = Math.Cos(rad);
                        var (jn, je) = DeltaMeters(p0.Latitude, p0.Longitude, session[prev.EndIdx].Latitude, session[prev.EndIdx].Longitude);
                        if (Math.Abs(jn * crossN + je * crossE) <= MergeMaxLateralDeviationMeters)
                        {
                            merged[^1] = (prev.StartIdx, raw.EndIdx, combBearing);
                            continue;
                        }
                    }
                }

                merged.Add(raw);
            }

            for (var m = 0; m < merged.Count; m++)
            {
                var (i0, i1, legBearing) = merged[m];
                var startsAtSessionEdge = m == 0;
                var endsAtSessionEdge = m == merged.Count - 1;

                // Include initial hover right after Arm if still within 2.5m of the row start.
                if (startsAtSessionEdge && i0 > 0)
                {
                    var hoverDist = CalculateHaversineMeters(
                        session[0].Latitude,
                        session[0].Longitude,
                        session[i0].Latitude,
                        session[i0].Longitude);
                    if (hoverDist <= 2.5 && (session[i0].RecordedAt - session[0].RecordedAt).TotalSeconds <= 10.0)
                    {
                        i0 = 0;
                    }
                }

                // Include final hover right before Disarm if still within 2.5m of the row end.
                if (endsAtSessionEdge && i1 < session.Count - 1)
                {
                    var hoverDist = CalculateHaversineMeters(
                        session[^1].Latitude,
                        session[^1].Longitude,
                        session[i1].Latitude,
                        session[i1].Longitude);
                    if (hoverDist <= 2.5 && (session[^1].RecordedAt - session[i1].RecordedAt).TotalSeconds <= 10.0)
                    {
                        i1 = session.Count - 1;
                    }
                }

                var first = session[i0];
                var last = session[i1];
                var duration = (last.RecordedAt - first.RecordedAt).TotalSeconds;
                var lengthM = CalculateHaversineMeters(first.Latitude, first.Longitude, last.Latitude, last.Longitude);

                // Only trim turn-in/turn-out edges for mid-flight U-turns; keep full Arm/Disarm endpoints (Pole 01 / Pole N).
                var trimStart = (!startsAtSessionEdge && duration > 4.0)
                    ? first.RecordedAt.AddSeconds(LegEdgeTrimSeconds)
                    : first.RecordedAt;
                var trimEnd = (!endsAtSessionEdge && duration > 4.0)
                    ? last.RecordedAt.AddSeconds(-LegEdgeTrimSeconds)
                    : last.RecordedAt;

                legs.Add(new FlightLeg(
                    LegIndex: legs.Count + 1,
                    StartTime: trimStart,
                    EndTime: trimEnd,
                    StartLat: first.Latitude,
                    StartLon: first.Longitude,
                    EndLat: last.Latitude,
                    EndLon: last.Longitude,
                    BearingDeg: legBearing,
                    LengthMeters: lengthM,
                    StartsAtSessionEdge: startsAtSessionEdge,
                    EndsAtSessionEdge: endsAtSessionEdge));
            }
        }

        return legs;
    }

    /// <summary>
    /// Detects a constant 30-minute-multiple timezone offset (e.g. +7h GoPro local EXIF vs Blackbox UTC)
    /// across a batch of capture timestamps so they align with the flight leg windows.
    /// </summary>
    public static TimeSpan EstimateBatchTimezoneOffset(
        IReadOnlyList<DateTimeOffset?> captureTimes,
        IReadOnlyList<FlightLeg> legs)
    {
        if (legs.Count == 0 || captureTimes.Count == 0)
        {
            return TimeSpan.Zero;
        }

        var validTimes = new List<DateTimeOffset>(captureTimes.Count);
        foreach (var t in captureTimes)
        {
            if (t.HasValue)
            {
                validTimes.Add(t.Value);
            }
        }

        if (validTimes.Count == 0)
        {
            return TimeSpan.Zero;
        }

        int CountMatches(TimeSpan offset)
        {
            var hits = 0;
            foreach (var t in validTimes)
            {
                var shifted = t - offset;
                foreach (var leg in legs)
                {
                    var startMargin = leg.StartsAtSessionEdge ? SessionEdgeMarginSeconds : TurnMarginSeconds;
                    var endMargin = leg.EndsAtSessionEdge ? SessionEdgeMarginSeconds : TurnMarginSeconds;
                    if (shifted >= leg.StartTime.AddSeconds(-startMargin) &&
                        shifted <= leg.EndTime.AddSeconds(endMargin))
                    {
                        hits++;
                        break;
                    }
                }
            }

            return hits;
        }

        var zeroHits = CountMatches(TimeSpan.Zero);
        if (zeroHits > 0)
        {
            return TimeSpan.Zero;
        }

        validTimes.Sort();
        var sampleTime = validTimes[validTimes.Count / 2];
        var bestOffset = TimeSpan.Zero;
        var bestHits = 0;

        foreach (var leg in legs)
        {
            var legMid = leg.StartTime.AddSeconds(leg.DurationSeconds * 0.5);
            var rawDeltaSeconds = (sampleTime - legMid).TotalSeconds;
            var candidateHalfHours = Math.Round(rawDeltaSeconds / 1800.0);
            if (Math.Abs(candidateHalfHours) is < 1 or > 28)
            {
                continue;
            }

            var candidateOffset = TimeSpan.FromMinutes(candidateHalfHours * 30.0);
            var hits = CountMatches(candidateOffset);
            if (hits > bestHits)
            {
                bestHits = hits;
                bestOffset = candidateOffset;
            }
        }

        return bestHits > 0 ? bestOffset : TimeSpan.Zero;
    }

    public static DirectionalMatchResult MatchDetection(
        double detectionLat,
        double detectionLon,
        DateTimeOffset? captureTimeUtc,
        IReadOnlyList<MissionDiseaseJobProcessor.PlantMatchTarget> poles,
        IReadOnlyList<TelemetryHeadingPoint> telemetry,
        IReadOnlyList<FlightLeg> legs,
        ComboInferencePolicy policy)
    {
        if (!policy.EnableDirectionalMatching ||
            !captureTimeUtc.HasValue ||
            legs.Count == 0)
        {
            var fallback = MissionDiseaseJobProcessor.MatchDetectionToPoles(
                detectionLat,
                detectionLon,
                poles,
                policy.MatchingToleranceMeters);

            return new DirectionalMatchResult(
                fallback,
                new DirectionalMatchMetadata(
                    DirectionalApplied: false,
                    LegIndex: null,
                    PositionSource: "IMAGE_EXIF",
                    HeadingDeg: null,
                    CameraLookDeg: null,
                    OffsetMeters: null,
                    CompensatedLat: null,
                    CompensatedLon: null,
                    AlongTrackMeters: null,
                    CrossTrackMeters: null,
                    RowProgressTime: null,
                    RowProgressPole: null,
                    SkipReason: null));
        }

        var alignedTimeUtc = captureTimeUtc.Value.AddSeconds(policy.TelemetryTimeOffsetSeconds);

        // GoPro internal GPS can drift 15-20m horizontally; when PreferTelemetryPosition is enabled,
        // keep a wider sanity radius on the raw EXIF point while trusting the Blackbox timestamp & track.
        var maxLegProximityM = policy.PreferTelemetryPosition
            ? 35.0
            : Math.Max(15.0, policy.CrossTrackToleranceMeters + policy.CameraOffsetMeters + 10.0);

        var leg = FindMatchingLeg(legs, alignedTimeUtc, detectionLat, detectionLon, maxLegProximityM);
        if (leg is null)
        {
            return new DirectionalMatchResult(
                new MissionDiseaseJobProcessor.PoleMatchOutcome(false, null, null, null, null, null, null, null, null, null),
                new DirectionalMatchMetadata(
                    DirectionalApplied: true,
                    LegIndex: null,
                    PositionSource: null,
                    HeadingDeg: null,
                    CameraLookDeg: null,
                    OffsetMeters: null,
                    CompensatedLat: null,
                    CompensatedLon: null,
                    AlongTrackMeters: null,
                    CrossTrackMeters: null,
                    RowProgressTime: null,
                    RowProgressPole: null,
                    SkipReason: "TURN_PHASE",
                    TimeOffsetSeconds: policy.TelemetryTimeOffsetSeconds));
        }

        var baseLat = detectionLat;
        var baseLon = detectionLon;
        var positionSource = "IMAGE_EXIF";

        if (policy.PreferTelemetryPosition &&
            TryInterpolateTelemetryPosition(telemetry, alignedTimeUtc, out var telLat, out var telLon))
        {
            baseLat = telLat;
            baseLon = telLon;
            positionSource = "TELEMETRY_INTERPOLATED";
        }

        var headingDeg = FindSmoothedTelemetryHeading(telemetry, alignedTimeUtc) ?? leg.BearingDeg;
        var cameraLookDeg = NormalizeAngleDeg(headingDeg + policy.CameraMountAngleDeg);
        var (compLat, compLon) = OffsetPointMeters(
            baseLat,
            baseLon,
            policy.CameraOffsetMeters,
            cameraLookDeg);

        var rowProgressTime = leg.DurationSeconds > 0.0
            ? Math.Clamp((alignedTimeUtc - leg.StartTime).TotalSeconds / leg.DurationSeconds, 0.0, 1.0)
            : 0.5;

        var legPoleProgress = ComputeLegPoleProgress(
            poles,
            leg,
            cameraLookDeg,
            policy.CameraOffsetMeters,
            policy.CrossTrackToleranceMeters,
            policy.MatchingToleranceMeters);
        var useProgressFilter = legPoleProgress.Count >= 3 && leg.DurationSeconds >= 3.0;

        var legRad = leg.BearingDeg * Math.PI / 180.0;
        var alongNorth = Math.Cos(legRad);
        var alongEast = Math.Sin(legRad);
        var crossNorth = -alongEast;
        var crossEast = alongNorth;

        MissionDiseaseJobProcessor.PlantMatchTarget? bestPole = null;
        var bestScore = double.MaxValue;
        var bestDist = double.MaxValue;
        var bestAlong = 0.0;
        var bestCross = 0.0;
        double? bestPoleProgress = null;

        var minAnyDist = double.MaxValue;

        foreach (var pole in poles)
        {
            var (dNorth, dEast) = DeltaMeters(compLat, compLon, pole.Latitude, pole.Longitude);
            var dAlong = dNorth * alongNorth + dEast * alongEast;
            var dCross = dNorth * crossNorth + dEast * crossEast;
            var dist = Math.Sqrt(dNorth * dNorth + dEast * dEast);

            if (dist < minAnyDist)
            {
                minAnyDist = dist;
            }

            if (Math.Abs(dCross) > policy.CrossTrackToleranceMeters)
            {
                continue;
            }

            if (dist > policy.MatchingToleranceMeters)
            {
                continue;
            }

            double? poleProgress = null;
            if (useProgressFilter && legPoleProgress.TryGetValue(pole, out var pProg))
            {
                poleProgress = pProg;
                if (Math.Abs(pProg - rowProgressTime) > policy.RowProgressTolerance)
                {
                    continue;
                }
            }

            var normAlong = dAlong / policy.MatchingToleranceMeters;
            var normCross = dCross / policy.CrossTrackToleranceMeters;
            var normProgress = poleProgress.HasValue && policy.RowProgressTolerance > 0.0
                ? 0.35 * ((poleProgress.Value - rowProgressTime) / policy.RowProgressTolerance)
                : 0.0;
            var score = Math.Sqrt(normAlong * normAlong + normCross * normCross + normProgress * normProgress);

            if (score < bestScore)
            {
                bestScore = score;
                bestDist = dist;
                bestPole = pole;
                bestAlong = dAlong;
                bestCross = dCross;
                bestPoleProgress = poleProgress;
            }
        }

        if (bestPole is null)
        {
            var reportedDist = double.IsFinite(minAnyDist) && minAnyDist < double.MaxValue ? minAnyDist : (double?)null;
            return new DirectionalMatchResult(
                new MissionDiseaseJobProcessor.PoleMatchOutcome(false, null, null, null, null, null, null, null, reportedDist, null),
                new DirectionalMatchMetadata(
                    DirectionalApplied: true,
                    LegIndex: leg.LegIndex,
                    PositionSource: positionSource,
                    HeadingDeg: Math.Round(headingDeg, 2),
                    CameraLookDeg: Math.Round(cameraLookDeg, 2),
                    OffsetMeters: policy.CameraOffsetMeters,
                    CompensatedLat: Math.Round(compLat, 7),
                    CompensatedLon: Math.Round(compLon, 7),
                    AlongTrackMeters: null,
                    CrossTrackMeters: null,
                    RowProgressTime: Math.Round(rowProgressTime, 4),
                    RowProgressPole: null,
                    SkipReason: "NO_POLE_IN_CORRIDOR",
                    TimeOffsetSeconds: policy.TelemetryTimeOffsetSeconds));
        }

        var matchConf = (decimal)Math.Round(Math.Max(0.1, 1.0 - (bestDist / policy.MatchingToleranceMeters)), 4);
        var outcome = new MissionDiseaseJobProcessor.PoleMatchOutcome(
            IsWithinThreshold: true,
            MatchedPlantId: bestPole.PlantId,
            PlantProfileId: bestPole.PlantProfileId,
            MappingCandidateId: bestPole.SourceCandidateId ?? bestPole.MappingCandidateId,
            MappingCandidateRecordId: bestPole.MappingCandidateId,
            PlantCode: bestPole.PlantCode,
            Row: bestPole.RowIndex,
            Col: bestPole.ColumnIndex,
            DistanceM: bestDist,
            MatchConf: matchConf);

        return new DirectionalMatchResult(
            outcome,
            new DirectionalMatchMetadata(
                DirectionalApplied: true,
                LegIndex: leg.LegIndex,
                PositionSource: positionSource,
                HeadingDeg: Math.Round(headingDeg, 2),
                CameraLookDeg: Math.Round(cameraLookDeg, 2),
                OffsetMeters: policy.CameraOffsetMeters,
                CompensatedLat: Math.Round(compLat, 7),
                CompensatedLon: Math.Round(compLon, 7),
                AlongTrackMeters: Math.Round(bestAlong, 3),
                CrossTrackMeters: Math.Round(bestCross, 3),
                RowProgressTime: Math.Round(rowProgressTime, 4),
                RowProgressPole: bestPoleProgress.HasValue ? Math.Round(bestPoleProgress.Value, 4) : null,
                SkipReason: null,
                TimeOffsetSeconds: policy.TelemetryTimeOffsetSeconds));
    }

    internal static bool TryInterpolateTelemetryPosition(
        IReadOnlyList<TelemetryHeadingPoint> telemetry,
        DateTimeOffset targetTime,
        out double latitude,
        out double longitude)
    {
        latitude = 0;
        longitude = 0;

        if (telemetry.Count == 0)
        {
            return false;
        }

        var lo = 0;
        var hi = telemetry.Count - 1;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (telemetry[mid].RecordedAt < targetTime)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        var right = telemetry[lo];
        if (lo == 0)
        {
            if (Math.Abs((right.RecordedAt - targetTime).TotalSeconds) > TelemetryPositionMaxGapSeconds)
            {
                return false;
            }

            latitude = right.Latitude;
            longitude = right.Longitude;
            return true;
        }

        var left = telemetry[lo - 1];
        if (targetTime > right.RecordedAt)
        {
            if ((targetTime - right.RecordedAt).TotalSeconds > TelemetryPositionMaxGapSeconds)
            {
                return false;
            }

            latitude = right.Latitude;
            longitude = right.Longitude;
            return true;
        }

        var spanSeconds = (right.RecordedAt - left.RecordedAt).TotalSeconds;
        if (spanSeconds > MaxTelemetryGapSeconds)
        {
            // Do not interpolate across an Arm/Disarm gap; clamp only if close to one side.
            var leftDiff = Math.Abs((targetTime - left.RecordedAt).TotalSeconds);
            var rightDiff = Math.Abs((right.RecordedAt - targetTime).TotalSeconds);
            var nearest = leftDiff <= rightDiff ? left : right;
            if (Math.Min(leftDiff, rightDiff) > TelemetryPositionMaxGapSeconds)
            {
                return false;
            }

            latitude = nearest.Latitude;
            longitude = nearest.Longitude;
            return true;
        }

        if (spanSeconds <= 1e-6)
        {
            latitude = right.Latitude;
            longitude = right.Longitude;
            return true;
        }

        var alpha = Math.Clamp((targetTime - left.RecordedAt).TotalSeconds / spanSeconds, 0.0, 1.0);
        latitude = left.Latitude + (right.Latitude - left.Latitude) * alpha;
        longitude = left.Longitude + (right.Longitude - left.Longitude) * alpha;
        return true;
    }

    private static FlightLeg? FindMatchingLeg(
        IReadOnlyList<FlightLeg> legs,
        DateTimeOffset time,
        double detectionLat,
        double detectionLon,
        double maxProximityMeters)
    {
        FlightLeg? best = null;
        var bestMargin = double.MaxValue;

        foreach (var leg in legs)
        {
            double margin;
            double allowedMargin;
            if (time < leg.StartTime)
            {
                margin = (leg.StartTime - time).TotalSeconds;
                allowedMargin = leg.StartsAtSessionEdge ? SessionEdgeMarginSeconds : TurnMarginSeconds;
            }
            else if (time > leg.EndTime)
            {
                margin = (time - leg.EndTime).TotalSeconds;
                allowedMargin = leg.EndsAtSessionEdge ? SessionEdgeMarginSeconds : TurnMarginSeconds;
            }
            else
            {
                margin = 0.0;
                allowedMargin = 0.0;
            }

            if (margin > allowedMargin)
            {
                continue;
            }

            var legRad = leg.BearingDeg * Math.PI / 180.0;
            var alongN = Math.Cos(legRad);
            var alongE = Math.Sin(legRad);
            var crossN = -alongE;
            var crossE = alongN;
            var (dn, de) = DeltaMeters(leg.StartLat, leg.StartLon, detectionLat, detectionLon);
            var along = dn * alongN + de * alongE;
            var cross = dn * crossN + de * crossE;

            if (Math.Abs(cross) > maxProximityMeters ||
                along < -maxProximityMeters ||
                along > leg.LengthMeters + maxProximityMeters)
            {
                continue;
            }

            if (margin == 0.0)
            {
                return leg;
            }

            if (margin < bestMargin)
            {
                bestMargin = margin;
                best = leg;
            }
        }

        return best;
    }

    private static double? FindSmoothedTelemetryHeading(
        IReadOnlyList<TelemetryHeadingPoint> telemetry,
        DateTimeOffset targetTime)
    {
        if (telemetry.Count == 0)
        {
            return null;
        }

        var lo = 0;
        var hi = telemetry.Count - 1;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (telemetry[mid].RecordedAt < targetTime)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        var sumSin = 0.0;
        var sumCos = 0.0;
        var count = 0;

        for (var i = lo; i < telemetry.Count; i++)
        {
            var diff = (telemetry[i].RecordedAt - targetTime).TotalSeconds;
            if (diff > HeadingSmoothWindowSeconds)
            {
                break;
            }

            if (telemetry[i].HeadingDeg is { } h)
            {
                var rad = h * Math.PI / 180.0;
                sumSin += Math.Sin(rad);
                sumCos += Math.Cos(rad);
                count++;
            }
        }

        for (var i = lo - 1; i >= 0; i--)
        {
            var diff = (targetTime - telemetry[i].RecordedAt).TotalSeconds;
            if (diff > HeadingSmoothWindowSeconds)
            {
                break;
            }

            if (telemetry[i].HeadingDeg is { } h)
            {
                var rad = h * Math.PI / 180.0;
                sumSin += Math.Sin(rad);
                sumCos += Math.Cos(rad);
                count++;
            }
        }

        if (count > 0 && (Math.Abs(sumSin) > 1e-9 || Math.Abs(sumCos) > 1e-9))
        {
            return NormalizeAngleDeg(Math.Atan2(sumSin, sumCos) * 180.0 / Math.PI);
        }

        var bestIdx = lo;
        var bestDiff = Math.Abs((telemetry[lo].RecordedAt - targetTime).TotalSeconds);
        if (lo > 0)
        {
            var prevDiff = Math.Abs((telemetry[lo - 1].RecordedAt - targetTime).TotalSeconds);
            if (prevDiff < bestDiff)
            {
                bestIdx = lo - 1;
                bestDiff = prevDiff;
            }
        }

        return bestDiff <= 4.5 ? telemetry[bestIdx].HeadingDeg : null;
    }

    private static Dictionary<MissionDiseaseJobProcessor.PlantMatchTarget, double> ComputeLegPoleProgress(
        IReadOnlyList<MissionDiseaseJobProcessor.PlantMatchTarget> poles,
        FlightLeg leg,
        double cameraLookDeg,
        double cameraOffsetMeters,
        double crossTrackToleranceM,
        double matchingToleranceM)
    {
        var result = new Dictionary<MissionDiseaseJobProcessor.PlantMatchTarget, double>();
        if (leg.LengthMeters <= 0.0)
        {
            return result;
        }

        var (shiftedStartLat, shiftedStartLon) = OffsetPointMeters(
            leg.StartLat,
            leg.StartLon,
            cameraOffsetMeters,
            cameraLookDeg);

        var legRad = leg.BearingDeg * Math.PI / 180.0;
        var alongNorth = Math.Cos(legRad);
        var alongEast = Math.Sin(legRad);
        var crossNorth = -alongEast;
        var crossEast = alongNorth;

        var corridorPoles = new List<(MissionDiseaseJobProcessor.PlantMatchTarget Pole, double Along)>();
        var minAlong = double.MaxValue;
        var maxAlong = double.MinValue;

        foreach (var pole in poles)
        {
            var (dNorth, dEast) = DeltaMeters(shiftedStartLat, shiftedStartLon, pole.Latitude, pole.Longitude);
            var along = dNorth * alongNorth + dEast * alongEast;
            var cross = dNorth * crossNorth + dEast * crossEast;

            if (Math.Abs(cross) <= crossTrackToleranceM + 0.5 &&
                along >= -matchingToleranceM &&
                along <= leg.LengthMeters + matchingToleranceM)
            {
                corridorPoles.Add((pole, along));
                if (along < minAlong) minAlong = along;
                if (along > maxAlong) maxAlong = along;
            }
        }

        var poleSpan = maxAlong - minAlong;
        var usePoleSpan = corridorPoles.Count >= 2 && poleSpan >= 1.0;

        foreach (var (pole, along) in corridorPoles)
        {
            var progress = usePoleSpan
                ? Math.Clamp((along - minAlong) / poleSpan, 0.0, 1.0)
                : Math.Clamp(along / leg.LengthMeters, 0.0, 1.0);
            result[pole] = progress;
        }

        return result;
    }

    private static (double Lat, double Lon) OffsetPointMeters(
        double lat,
        double lon,
        double distanceMeters,
        double bearingDeg)
    {
        if (distanceMeters == 0.0)
        {
            return (lat, lon);
        }

        var rad = bearingDeg * Math.PI / 180.0;
        var dNorth = distanceMeters * Math.Cos(rad);
        var dEast = distanceMeters * Math.Sin(rad);
        var cosLat = Math.Max(0.01, Math.Cos(lat * Math.PI / 180.0));
        var newLat = lat + (dNorth / MetersPerDegLat);
        var newLon = lon + (dEast / (MetersPerDegLat * cosLat));
        return (newLat, newLon);
    }

    private static (double NorthMeters, double EastMeters) DeltaMeters(
        double fromLat,
        double fromLon,
        double toLat,
        double toLon)
    {
        var avgLatRad = ((fromLat + toLat) * 0.5) * Math.PI / 180.0;
        var cosLat = Math.Max(0.01, Math.Cos(avgLatRad));
        var dNorth = (toLat - fromLat) * MetersPerDegLat;
        var dEast = (toLon - fromLon) * MetersPerDegLat * cosLat;
        return (dNorth, dEast);
    }

    private static double CalculateBearingDeg(double lat1, double lon1, double lat2, double lon2)
    {
        var phi1 = lat1 * Math.PI / 180.0;
        var phi2 = lat2 * Math.PI / 180.0;
        var dLon = (lon2 - lon1) * Math.PI / 180.0;
        var y = Math.Sin(dLon) * Math.Cos(phi2);
        var x = Math.Cos(phi1) * Math.Sin(phi2) - Math.Sin(phi1) * Math.Cos(phi2) * Math.Cos(dLon);
        return NormalizeAngleDeg(Math.Atan2(y, x) * 180.0 / Math.PI);
    }

    private static double CalculateHaversineMeters(double lat1, double lon1, double lat2, double lon2)
    {
        var dLat = (lat2 - lat1) * Math.PI / 180.0;
        var dLon = (lon2 - lon1) * Math.PI / 180.0;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0) *
                Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return EarthRadiusMeters * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    private static double NormalizeAngleDeg(double deg)
    {
        var wrapped = ((deg % 360.0) + 360.0) % 360.0;
        return wrapped >= 360.0 ? 0.0 : wrapped;
    }

    private static double ShortestAngleDiffDeg(double fromDeg, double toDeg)
    {
        var diff = NormalizeAngleDeg(toDeg - fromDeg);
        return diff > 180.0 ? diff - 360.0 : diff;
    }
}
