## 变更内容

<!-- 说明真实改动与目的；关联 issue：Fixes #... -->

## 范围外事项

<!-- 明确本 PR 不包含什么，避免范围蔓延 -->

## 验收与验证

<!-- 列出实际执行的命令/测试/基准与结果；未执行项说明原因 -->

- [ ] `dotnet format WinTask.slnx --verify-no-changes`
- [ ] `dotnet build WinTask.slnx -c Release` 与 `dotnet test --solution WinTask.slnx -c Release`（含 ArchitectureTests/Headless/黄金截图）
- [ ] AOT 发布/冒烟（如涉及发布路径）
- [ ] 性能门禁/基准（如涉及热路径）
- [ ] 文档/验收表已同步

## 风险与回滚

<!-- 权限/兼容性/性能/数据影响；如何回滚 -->

## 检查清单

- [ ] 已报告实际验证结果与未验证项；未删测试/弱化断言/压制警告
- [ ] 未提交密钥/签名/个人材料/未脱敏日志或无关文件
- [ ] 安全边界变更已按 `docs/wintask-security-ipc-design.md` 更新文档与测试
