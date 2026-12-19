namespace Workbench;

/// <summary>
/// Stylesheet of the notification email. Email clients need a head style block with classes (no external CSS, no CSS variables).
/// Outlook desktop (Word engine) ignores media queries, border radius and flex, so layout is table based.
/// Dark mode: prefers-color-scheme for Apple Mail/Outlook mobile/new Outlook, [data-ogsc]/[data-ogsb] for Outlook.com.
/// </summary>
internal static class EmailStyles
{
    public const string Css = """
        body, table, td, a { -webkit-text-size-adjust: 100%; -ms-text-size-adjust: 100%; }
        table, td { mso-table-lspace: 0pt; mso-table-rspace: 0pt; border-collapse: collapse; }
        body { margin: 0; padding: 0; width: 100% !important; background-color: #f4f6fa; font-family: 'Segoe UI', -apple-system, BlinkMacSystemFont, Roboto, Helvetica, Arial, sans-serif; }
        .page { background-color: #f4f6fa; }
        .wrap { width: 100%; max-width: 600px; }
        .band { background-color: #12263a; padding: 18px 24px; }
        .brand { font-size: 15px; font-weight: 600; color: #e2edf6; letter-spacing: 0.2px; }
        .brand-sub { font-size: 12px; color: #b7ccdd; }
        .card { background-color: #ffffff; padding: 28px 24px 24px 24px; border: 1px solid #dbe3ec; }
        .pill { font-size: 13px; font-weight: 700; padding: 6px 14px; color: #ffffff; background-color: #006f66; }
        .pill-NewlyAssigned, .pill-ReadyForPeerReview { background-color: #006f66; }
        .pill-Returned { background-color: #9e5b08; }
        .pill-Unassigned, .pill-Deleted { background-color: #a13a3a; }
        .pill-DueDateChanged { background-color: #2164a2; }
        .pill-StatusChanged { background-color: #6951b6; }
        .ewcr { font-size: 13px; font-weight: 600; color: #6951b6; padding-top: 18px; }
        .title { font-size: 22px; line-height: 28px; font-weight: 700; color: #192c40; padding-top: 4px; }
        .lead { font-size: 15px; line-height: 22px; color: #36495c; padding-top: 12px; }
        .facts { border: 1px solid #dbe3ec; background-color: #f7f9fc; }
        .fact-icon { width: 34px; padding: 10px 0 10px 12px; font-size: 16px; font-family: 'Segoe UI Emoji', 'Apple Color Emoji', 'Noto Color Emoji', 'Segoe UI Symbol', sans-serif; border-top: 1px solid #e3e9f0; }
        .fact-label { width: 120px; padding: 10px 8px; font-size: 13px; color: #52677b; border-top: 1px solid #e3e9f0; }
        .fact-value { padding: 10px 12px 10px 0; font-size: 14px; font-weight: 600; color: #192c40; border-top: 1px solid #e3e9f0; }
        .fact-first { border-top: 0; }
        .spacer { font-size: 1px; line-height: 20px; height: 20px; }
        .btn-cell { background-color: #006f66; padding: 0; }
        .btn { display: inline-block; padding: 13px 26px; font-size: 15px; font-weight: 700; color: #ffffff; text-decoration: none; background-color: #006f66; }
        .link { font-size: 14px; color: #006f66; text-decoration: underline; padding-top: 12px; }
        .link a { color: #006f66; }
        .foot { padding: 18px 24px 8px 24px; font-size: 12px; line-height: 18px; color: #52677b; }
        .foot a { color: #52677b; text-decoration: underline; }
        .hide { display: none; font-size: 1px; line-height: 1px; max-height: 0; max-width: 0; opacity: 0; overflow: hidden; mso-hide: all; }
        @media only screen and (max-width: 620px) {
          .wrap { width: 100% !important; }
          .card { padding: 22px 16px 20px 16px !important; }
          .band { padding: 14px 16px !important; }
          .title { font-size: 20px !important; line-height: 26px !important; }
          .fact-label { width: 96px !important; }
          .btn { display: block !important; text-align: center !important; }
        }
        @media (prefers-color-scheme: dark) {
          body, .page { background-color: #0e1924 !important; }
          .band { background-color: #102133 !important; }
          .card { background-color: #182737 !important; border-color: #2a3d52 !important; }
          .title { color: #edf4fb !important; }
          .lead { color: #b4c5d6 !important; }
          .ewcr { color: #c5adff !important; }
          .facts { background-color: #14212f !important; border-color: #2a3d52 !important; }
          .fact-icon, .fact-label, .fact-value { border-top-color: #2a3d52 !important; }
          .fact-label { color: #b4c5d6 !important; }
          .fact-value { color: #edf4fb !important; }
          .btn-cell, .btn { background-color: #65dfc9 !important; color: #06201c !important; }
          .link, .link a { color: #65dfc9 !important; }
          .foot, .foot a { color: #9fb2c4 !important; }
          .pill { color: #06201c !important; }
          .pill-NewlyAssigned, .pill-ReadyForPeerReview { background-color: #65dfc9 !important; }
          .pill-Returned { background-color: #f2b45a !important; }
          .pill-Unassigned, .pill-Deleted { background-color: #ff9e9e !important; }
          .pill-DueDateChanged { background-color: #8ec5f5 !important; }
          .pill-StatusChanged { background-color: #c5adff !important; }
        }
        [data-ogsb] body, [data-ogsb] .page { background-color: #0e1924 !important; }
        [data-ogsb] .band { background-color: #102133 !important; }
        [data-ogsb] .card { background-color: #182737 !important; border-color: #2a3d52 !important; }
        [data-ogsb] .facts { background-color: #14212f !important; border-color: #2a3d52 !important; }
        [data-ogsb] .btn-cell, [data-ogsb] .btn { background-color: #65dfc9 !important; }
        [data-ogsb] .pill-NewlyAssigned, [data-ogsb] .pill-ReadyForPeerReview { background-color: #65dfc9 !important; }
        [data-ogsb] .pill-Returned { background-color: #f2b45a !important; }
        [data-ogsb] .pill-Unassigned, [data-ogsb] .pill-Deleted { background-color: #ff9e9e !important; }
        [data-ogsb] .pill-DueDateChanged { background-color: #8ec5f5 !important; }
        [data-ogsb] .pill-StatusChanged { background-color: #c5adff !important; }
        [data-ogsc] .title, [data-ogsc] .fact-value { color: #edf4fb !important; }
        [data-ogsc] .lead, [data-ogsc] .fact-label { color: #b4c5d6 !important; }
        [data-ogsc] .ewcr { color: #c5adff !important; }
        [data-ogsc] .btn { color: #06201c !important; }
        [data-ogsc] .pill { color: #06201c !important; }
        [data-ogsc] .link, [data-ogsc] .link a { color: #65dfc9 !important; }
        [data-ogsc] .foot, [data-ogsc] .foot a { color: #9fb2c4 !important; }
        """;
}
