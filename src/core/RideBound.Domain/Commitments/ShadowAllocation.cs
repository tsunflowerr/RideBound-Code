namespace RideBound.Domain.Commitments;

// Nhóm Shadow của khách, chốt ở lần báo giờ đầu: Guaranteed có hạn mức 0, Allowed được cả khoảng dự phòng.
public enum ShadowAllocationClass
{
    Guaranteed = 0,
    Allowed = 1,
}

// Nhóm của một khách kèm điểm Shadow đã dùng để xếp nhóm (điểm lưu dạng chuỗi thập phân).
public sealed record ShadowAllocation(ShadowAllocationClass Class, string Score)
{
    public ShadowAllocationClass Class { get; } = Enum.IsDefined(Class)
        ? Class
        : throw new ArgumentOutOfRangeException(nameof(Class));

    public string Score { get; } = !string.IsNullOrWhiteSpace(Score)
        ? Score
        : throw new ArgumentException("A shadow allocation records its score.", nameof(Score));

    public static ShadowAllocation From(double score, double threshold)
    {
        if (!double.IsFinite(score))
        {
            throw new ArgumentOutOfRangeException(nameof(score), "A shareability score is finite.");
        }

        // Điểm không vượt ngưỡng θ thì vào nhóm Guaranteed, vượt thì vào nhóm Allowed.
        return new ShadowAllocation(
            score <= threshold ? ShadowAllocationClass.Guaranteed : ShadowAllocationClass.Allowed,
            score.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
    }
}
