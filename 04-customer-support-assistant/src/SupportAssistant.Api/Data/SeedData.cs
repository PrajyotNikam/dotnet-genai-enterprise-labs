namespace SupportAssistant.Api.Data;

/// <summary>Fictional help-centre articles the bot can search (retrieval via a Semantic Kernel plugin).</summary>
public static class SeedData
{
    public static KnowledgeArticle[] KnowledgeArticles { get; } =
    [
        new()
        {
            Id = 1, Title = "Delivery times and tracking", Category = "Shipping",
            Keywords = "delivery shipping tracking late delayed courier where is my order",
            Content = "Standard delivery takes 3-5 business days; express takes 1-2 business days. A tracking link is e-mailed when the order ships. If tracking has not updated for 3 business days, we open a trace with the courier and can reship or refund once the trace confirms the parcel is lost (usually within 5 business days).",
        },
        new()
        {
            Id = 2, Title = "Returns and refunds", Category = "Returns & Refunds",
            Keywords = "return refund money back exchange damaged wrong item",
            Content = "Items can be returned within 30 days of delivery in original condition. Damaged or wrong items are collected free of charge. Refunds go to the original payment method within 5-7 business days after the return is inspected. Exchanges are processed as a return plus a new order.",
        },
        new()
        {
            Id = 3, Title = "Password reset and account lockout", Category = "Account & Login",
            Keywords = "password reset login locked account two factor 2fa sign in",
            Content = "Use 'Forgot password' on the sign-in page to receive a reset link valid for 30 minutes. After 5 failed attempts the account locks for 15 minutes. If the 2FA device is lost, support must verify identity before 2FA can be reset; this cannot be done by the virtual assistant.",
        },
        new()
        {
            Id = 4, Title = "Billing, invoices and double charges", Category = "Billing",
            Keywords = "invoice bill charged twice double charge payment failed card vat receipt",
            Content = "Invoices are available under Account > Orders. A pending authorisation may look like a double charge; it disappears within 3-5 business days. If two completed charges appear for one order, a billing specialist refunds the duplicate within 2 business days.",
        },
        new()
        {
            Id = 5, Title = "Warranty and technical troubleshooting", Category = "Technical Issue",
            Keywords = "not working broken warranty repair device error troubleshoot reset firmware",
            Content = "All devices carry a 2-year warranty. First try a restart and the latest firmware update from the support site. If the fault persists, we arrange a free warranty repair or replacement; proof of purchase is the order number.",
        },
        new()
        {
            Id = 6, Title = "Order changes and cancellations", Category = "Shipping",
            Keywords = "cancel order change address modify order",
            Content = "Orders can be cancelled or have their address changed until they are dispatched, normally within 2 hours of purchase. After dispatch, refuse the delivery or start a return instead.",
        },
        new()
        {
            Id = 7, Title = "Suspicious activity and fraud", Category = "Fraud & Security",
            Keywords = "fraud unauthorised hacked stolen suspicious scam phishing",
            Content = "If you see orders you did not place, change your password immediately. Our security team investigates unauthorised orders and refunds confirmed fraud in full. Never share one-time codes with anyone, including staff.",
        },
        new()
        {
            Id = 8, Title = "Product availability and pre-orders", Category = "Product Inquiry",
            Keywords = "in stock availability pre-order restock specifications compatible",
            Content = "Product pages show live stock. Pre-orders are charged when they ship, and restock alerts can be enabled from the product page. Compatibility details are listed under the Specifications tab.",
        },
    ];
}
