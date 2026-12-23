using System;
using System.Collections.Generic;
using System.Globalization;
using AwAUI.UI;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>Why Slow DiagnosisStrip: max 3 cards sorted by severity with clickable evidence and dismiss.</summary>
public static class DiagnosisUi
{
    public static bool HasVisible(AppModel model)
    {
        if (!model.Settings.Diagnosis.ShowBanners)
        {
            return false;
        }

        DiagnosisReport report = model.DiagnosisState.Value;
        UiState ui = model.Ui.Value;
        for (int i = 0; i < report.Diagnoses.Count; i++)
        {
            if (!ui.DismissedDiagnosisRules.Contains(report.Diagnoses[i].RuleId))
            {
                return true;
            }
        }

        return false;
    }

    public static Node BuildStrip(AppModel model, int maxCards = 3, bool compact = false, bool includeHistoryHint = false, bool banner = false)
    {
        DiagnosisReport report = model.DiagnosisState.Value;
        UiState ui = model.Ui.Value;
        var visible = new List<Diagnosis>();
        for (int i = 0; i < report.Diagnoses.Count && visible.Count < 32; i++)
        {
            Diagnosis diagnosis = report.Diagnoses[i];
            if (!ui.DismissedDiagnosisRules.Contains(diagnosis.RuleId))
            {
                visible.Add(diagnosis);
            }
        }

        var container = new Div { Class = "wt-diag-strip" + (compact ? " compact" : string.Empty), AriaLabel = "诊断建议" };
        if (banner)
        {
            container.Children.Add(BuildBannerStripHead(model, visible.Count));
            if (visible.Count > maxCards)
            {
                container.Children.Add(BuildCompactStrip(model, visible));
                return container;
            }
        }

        if (includeHistoryHint)
        {
            var head = new Div { Class = "wt-diag-head" };
            head.Children.Add(new Text("诊断建议") { Class = "wt-hist-card-title" });
            var headRight = new Div { Class = "wt-diag-head-actions" };
            string meta = report.IsPartial
                ? "部分结果 · " + report.ElapsedMs.ToString("0.0", CultureInfo.InvariantCulture) + " ms"
                : "单轮 " + report.ElapsedMs.ToString("0.0", CultureInfo.InvariantCulture) + " ms · 本地确定性规则";
            headRight.Children.Add(new Text(meta) { Class = "wt-hist-muted" });
            headRight.Children.Add(UiKit.Button("历史警告", model.OpenWarningCenter, "small ghost", tooltip: "查看历史警告", icon: WtIcons.History));
            head.Children.Add(headRight);
            container.Children.Add(head);
        }

        if (visible.Count == 0)
        {
            container.Children.Add(new Text("暂无诊断建议（规则每 5 秒在后台评估，单轮 ≤20 ms，无云/AI 依赖）") { Class = "wt-hist-empty-line" });
            return container;
        }

        int shownCards = Math.Min(visible.Count, maxCards);
        for (int i = 0; i < shownCards; i++)
        {
            Diagnosis diagnosis = visible[i];
            string severity = diagnosis.Severity switch
            {
                DiagnosisSeverity.Critical => "critical",
                DiagnosisSeverity.Warning => "warning",
                _ => "info",
            };
            if (banner)
            {
                container.Children.Add(BuildBanner(model, diagnosis, severity));
                continue;
            }

            var card = new Div { Class = "wt-diag-card " + severity, AriaLabel = diagnosis.Title };
            var cardHead = new Div { Class = "wt-diag-card-head" };
            cardHead.Children.Add(new Span(severity == "critical" ? "严重" : severity == "warning" ? "警告" : "提示")
            {
                Class = "wt-diag-sev " + severity,
            });
            cardHead.Children.Add(new Text(diagnosis.Title) { Class = "wt-diag-title" });
            cardHead.Children.Add(new Text((diagnosis.Confidence * 100).ToString("0", CultureInfo.InvariantCulture) + "%")
            {
                Class = "wt-diag-confidence",
            });
            if (diagnosis.IsPartial)
            {
                cardHead.Children.Add(new Span("部分结果") { Class = "wt-mini-badge" });
            }

            cardHead.Children.Add(UiKit.IconButton(
                WtIcons.X,
                () => model.DismissDiagnosis(diagnosis.RuleId),
                "关闭诊断 " + diagnosis.Title,
                tooltip: "关闭此诊断建议",
                size: 14));
            card.Children.Add(cardHead);
            card.Children.Add(new Div { Class = "wt-diag-summary", Children = [new Text(diagnosis.Summary)] });

            if (diagnosis.Evidence is { Count: > 0 } evidence)
            {
                var evidenceList = new Div { Class = "wt-diag-evidence" };
                for (int e = 0; e < evidence.Count && e < 3; e++)
                {
                    DiagnosisEvidence item = evidence[e];
                    bool clickable = item.ProcessKey is not null || item.TimestampUnixMs is not null || item.TargetPage is not null || item.Metric is not null;
                    var row = new Div
                    {
                        Class = "wt-diag-evidence-row" + (clickable ? " clickable" : string.Empty),
                        Role = clickable ? Role.Button : Role.None,
                        TabIndex = clickable ? 0 : -1,
                        Children =
                        [
                            new Span(item.Label) { Class = "wt-diag-evidence-label" },
                            new Span(item.Value) { Class = "wt-diag-evidence-value" },
                        ],
                    };
                    if (clickable)
                    {
                        DiagnosisEvidence captured = item;
                        row.OnClick = e2 =>
                        {
                            e2.StopPropagation();
                            JumpToEvidence(model, captured);
                        };
                    }

                    evidenceList.Children.Add(row);
                }

                card.Children.Add(evidenceList);
            }

            if (!string.IsNullOrEmpty(diagnosis.Explanation))
            {
                card.Children.Add(new Text(diagnosis.Explanation!) { Class = "wt-diag-explanation" });
            }

            if (diagnosis.Actions is { Count: > 0 } actions)
            {
                var actionRow = new Div { Class = "wt-diag-actions" };
                for (int a = 0; a < actions.Count && a < 3; a++)
                {
                    SuggestedAction action = actions[a];
                    SuggestedAction captured = action;
                    string label = action.Label;
                    if (action.Kind == DiagnosisActionKind.CopySummary && string.IsNullOrEmpty(action.Description))
                    {
                        continue;
                    }

                    actionRow.Children.Add(UiKit.Button(label, () => model.ExecuteDiagnosisAction(captured), "small"));
                }

                if (actionRow.Children.Count > 0)
                {
                    card.Children.Add(actionRow);
                }
            }

            container.Children.Add(card);
        }

        return container;
    }

    private static Node BuildBannerStripHead(AppModel model, int visibleCount)
    {
        var head = new Div { Class = "wt-diag-strip-head" };
        var title = new Div
        {
            Class = "wt-diag-strip-title",
            Children =
            [
                UiKit.Icon(WtIcons.Alert, 14),
                new Text("诊断提醒"),
                new Span(visibleCount.ToString(CultureInfo.InvariantCulture)) { Class = "wt-mini-badge" },
            ],
        };
        head.Children.Add(title);

        var controls = new Div { Class = "wt-diag-strip-controls" };
        bool enabled = model.Settings.Diagnosis.ShowBanners;
        var toggle = new Div
        {
            Class = "wt-switch" + (enabled ? " on" : string.Empty),
            Role = Role.Switch,
            TabIndex = 0,
            AriaLabel = "显示诊断警告横幅",
            Children = [new Div { Class = "wt-switch-knob" }],
        };
        toggle.Attributes["aria-checked"] = enabled ? "true" : "false";
        toggle.OnClick = e =>
        {
            e.StopPropagation();
            model.SetDiagnosisBannersEnabled(!enabled);
        };
        toggle.OnKeyDown = e =>
        {
            if (e.Key is "Enter" or " ")
            {
                e.PreventDefault();
                model.SetDiagnosisBannersEnabled(!enabled);
            }
        };
        var switchLabel = new Div
        {
            Class = "wt-diag-switch-label",
            Role = Role.Button,
            TabIndex = -1,
            Children = [new Text("显示横幅"), toggle],
        };
        switchLabel.OnClick = e =>
        {
            e.StopPropagation();
            model.SetDiagnosisBannersEnabled(!enabled);
        };
        controls.Children.Add(switchLabel);

        int historyCount = model.WarningHistory.Value.Count;
        controls.Children.Add(UiKit.Button(
            historyCount > 0 ? "历史警告 (" + historyCount.ToString(CultureInfo.InvariantCulture) + ")" : "历史警告",
            model.OpenWarningCenter,
            "small ghost",
            tooltip: "查看历史警告（横幅消失后仍可回看）",
            icon: WtIcons.History));
        head.Children.Add(controls);
        return head;
    }

    private static Node BuildBanner(AppModel model, Diagnosis diagnosis, string severity)
    {
        var card = new Div { Class = "wt-diag-card wt-diag-banner " + severity, AriaLabel = diagnosis.Title };
        var head = new Div { Class = "wt-diag-card-head wt-diag-banner-head" };
        head.Children.Add(new Span(severity == "critical" ? "严重" : severity == "warning" ? "警告" : "提示")
        {
            Class = "wt-diag-sev " + severity,
        });
        head.Children.Add(new Text(diagnosis.Title) { Class = "wt-diag-title" });
        head.Children.Add(new Text((diagnosis.Confidence * 100).ToString("0", CultureInfo.InvariantCulture) + "%")
        {
            Class = "wt-diag-confidence",
        });
        if (diagnosis.IsPartial)
        {
            head.Children.Add(new Span("部分结果") { Class = "wt-mini-badge" });
        }

        head.Children.Add(new Div { Class = "wt-diag-summary wt-diag-banner-summary", Children = [new Text(diagnosis.Summary)] });
        head.Children.Add(UiKit.IconButton(
            WtIcons.X,
            () => model.DismissDiagnosis(diagnosis.RuleId),
            "关闭诊断 " + diagnosis.Title,
            tooltip: "关闭此诊断建议",
            size: 16));
        card.Children.Add(head);

        if (diagnosis.Actions is { Count: > 0 } actions)
        {
            var actionRow = new Div { Class = "wt-diag-actions wt-diag-banner-actions" };
            for (int a = 0; a < actions.Count && a < 3; a++)
            {
                SuggestedAction action = actions[a];
                if (action.Kind == DiagnosisActionKind.CopySummary && string.IsNullOrEmpty(action.Description))
                {
                    continue;
                }

                SuggestedAction captured = action;
                actionRow.Children.Add(UiKit.Button(action.Label, () => model.ExecuteDiagnosisAction(captured), "small"));
            }

            if (actionRow.Children.Count > 0)
            {
                card.Children.Add(actionRow);
            }
        }

        return card;
    }

    private static Node BuildCompactStrip(AppModel model, List<Diagnosis> diagnoses)
    {
        var row = new Div
        {
            Class = "wt-diag-compact-row",
            AriaLabel = "诊断提醒（" + diagnoses.Count.ToString(CultureInfo.InvariantCulture) + " 条）",
        };
        int shown = Math.Min(diagnoses.Count, 10);
        for (int i = 0; i < shown; i++)
        {
            Diagnosis diagnosis = diagnoses[i];
            string severity = diagnosis.Severity switch
            {
                DiagnosisSeverity.Critical => "critical",
                DiagnosisSeverity.Warning => "warning",
                _ => "info",
            };
            var block = new Div
            {
                Class = "wt-diag-compact " + severity,
                Role = Role.Button,
                TabIndex = 0,
                AriaLabel = diagnosis.Title + "，" + diagnosis.Summary,
                Children =
                [
                    new Text(diagnosis.Title) { Class = "wt-diag-compact-title" },
                    new Text(diagnosis.Summary) { Class = "wt-diag-compact-summary" },
                ],
            };
            block.Attributes["title"] = diagnosis.Title + " · " + diagnosis.Summary;
            block.OnClick = e =>
            {
                e.StopPropagation();
                model.OpenWarningCenter();
            };
            block.OnKeyDown = e =>
            {
                if (e.Key is "Enter" or " ")
                {
                    e.PreventDefault();
                    model.OpenWarningCenter();
                }
            };
            row.Children.Add(block);
        }

        if (diagnoses.Count > shown)
        {
            var more = new Div
            {
                Class = "wt-diag-compact-more",
                Role = Role.Button,
                TabIndex = 0,
                AriaLabel = "查看全部 " + diagnoses.Count.ToString(CultureInfo.InvariantCulture) + " 条报警",
                Children = [new Text("⋯")],
            };
            more.Attributes["title"] = "查看全部报警（" + diagnoses.Count.ToString(CultureInfo.InvariantCulture) + " 条）";
            more.OnClick = e =>
            {
                e.StopPropagation();
                model.OpenWarningCenter();
            };
            more.OnKeyDown = e =>
            {
                if (e.Key is "Enter" or " ")
                {
                    e.PreventDefault();
                    model.OpenWarningCenter();
                }
            };
            row.Children.Add(more);
        }

        return row;
    }

    internal static Node BuildWarningHistoryRow(AppModel model, WarningHistoryEntry entry)
    {
        bool jumpable = (entry.ProcessKey is { } key && !key.IsEmpty)
            || entry.ReplayUnixMs is not null
            || entry.Metric is not null
            || entry.TargetPage is not null;
        string severity = entry.Severity is "critical" or "error" ? "critical" : entry.Severity == "info" ? "info" : "warning";
        string severityLabel = severity == "critical" ? "严重" : severity == "info" ? "提示" : "警告";
        var row = new Div
        {
            Class = "wt-warn-history-row" + (jumpable ? " clickable" : string.Empty),
            Role = jumpable ? Role.Button : Role.None,
            TabIndex = jumpable ? 0 : -1,
            AriaLabel = (jumpable ? "查看警告：" : "警告：") + entry.Title + " " + AppModel.FormatHistoryTime(entry.TimestampUnixMs),
            Children =
            [
                new Div
                {
                    Class = "wt-warn-history-head",
                    Children =
                    [
                        new Span(severityLabel) { Class = "wt-diag-sev " + severity },
                        new Span(entry.Source == "toast" ? "提示" : "诊断") { Class = "wt-mini-badge" },
                        new Span(entry.Title) { Class = "wt-warn-history-title" },
                        new Span(AppModel.FormatHistoryTime(entry.TimestampUnixMs)) { Class = "wt-warn-history-meta" },
                    ],
                },
                new Text(entry.Summary) { Class = "wt-warn-history-summary" },
            ],
        };
        if (jumpable)
        {
            WarningHistoryEntry captured = entry;
            row.OnClick = e =>
            {
                e.StopPropagation();
                model.OpenWarningHistoryEntry(captured);
            };
            row.OnKeyDown = e =>
            {
                if (e.Key is "Enter" or " ")
                {
                    e.PreventDefault();
                    model.OpenWarningHistoryEntry(captured);
                }
            };
        }

        return row;
    }

    public static void JumpToEvidence(AppModel model, DiagnosisEvidence evidence)
    {
        if (evidence.ProcessKey is { } key)
        {
            model.OpenHistoricalProcess(key, evidence.ProcessName);
        }
        else if (evidence.TimestampUnixMs is { } timestamp)
        {
            model.SetPage(AppPage.History);
            _ = model.ReplayHistoryAsync(timestamp);
        }
        else if (evidence.Metric is { } metric)
        {
            model.SetHistoryMetric(metric);
            model.SetPage(AppPage.Performance);
        }
        else if (evidence.TargetPage is { } page)
        {
            model.SetPage(page);
        }
    }
}
