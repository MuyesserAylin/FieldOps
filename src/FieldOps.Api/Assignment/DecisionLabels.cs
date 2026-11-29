namespace FieldOps.Api.Assignment;

// Karar sayfasında gösterilen Türkçe etiketler (diğer etiket sınıflarıyla aynı kalıp: ad gelir, Türkçesi döner).
public static class EliminationReasonLabels
{
    public static string Get(string reason) => reason switch
    {
        "MissingSkill" => "İşin istediği becerisi yok",
        "NotOnShift" => "Şu an vardiyada değil",
        "NotIdle" => "Boşta değil",
        "StaleLocation" => "Konum bilgisi eski",
        "TooFar" => "Çok uzak",
        "RejectedThisJob" => "Bu işi daha önce reddetti",
        "CoolingDown" => "Bekletme süresinde",
        _ => reason
    };
}

public static class WeightSetLabels
{
    public static string Get(string weightSet) => weightSet switch
    {
        "Urgent" => "Acil (kritik ve yüksek işler)",
        "Normal" => "Normal (orta ve düşük işler)",
        _ => weightSet
    };
}