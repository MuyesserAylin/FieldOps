namespace FieldOps.Api.Assignment;

// Karar sayfasında gösterilen bir aday: sıra, ekip, mesafe, dört not ve toplam puan (hepsi 0-100).
// Latitude/Longitude: ekibin ŞU ANKİ konumu (harita için; karar anındaki konum kayıtlı değil).
public sealed record DecisionCandidateRow(
    int Rank,
    int TeamId,
    string TeamName,
    double DistanceKm,
    double DistanceScore,
    double WorkloadScore,
    double SkillScore,
    double ResponseScore,
    double TotalScore,
    double Latitude,
    double Longitude);

// Karar sayfasında gösterilen bir elenen ekip. Reason: EliminationReason'ın adı (ör. "TooFar"); Türkçesi EliminationReasonLabels'ta.
public sealed record DecisionEliminatedRow(
    int TeamId,
    string TeamName,
    double DistanceKm,
    string Reason,
    double Latitude,
    double Longitude);

// Bir atama kararının sayfada gösterilecek tüm hâli. Sadece okunur veridir.
// DecisionUrgency: karar anında kullanılan GÜNCEL aciliyet (bekleme yüzünden işin başlangıç aciliyetinden yüksek olabilir).
// JobLatitude/JobLongitude: işin konumu (harita için).
// Candidates: sıra 1 = önerilen ekip, en iyiden en kötüye sıralı. Eliminated: eleme kural sırasına, sonra yakından uzağa.
public sealed record DecisionDetail(
    long DecisionId,
    DateTimeOffset DecidedAt,
    string DecisionUrgency,
    string WeightSet,
    long JobId,
    string TrackingCode,
    string FaultType,
    string JobStatus,
    string JobInitialUrgency,
    double JobLatitude,
    double JobLongitude,
    IReadOnlyList<DecisionCandidateRow> Candidates,
    IReadOnlyList<DecisionEliminatedRow> Eliminated);