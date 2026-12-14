namespace Contoso.eShop.Core;

public sealed record ProductReview(
    string Id,
    string ProductSku,
    string ReviewerName,
    int Rating,
    string Title,
    string Body,
    DateOnly ReviewDate,
    bool VerifiedPurchase,
    int HelpfulVotes);
