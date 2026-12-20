## 变更内容

<!-- 说明真实改动与目的；关联 issue：Fixes #... -->

## 范围外事项

<!-- 明确本 PR 不包含什么，避免范围蔓延 -->

## 验收与验证

<!-- 列出实际执行的命令/测试/基准与结果；未执行项说明原因 -->

- [ ] `dotnet format --verify-no-changes`
- [ ] `awaui format --check .` / `awaui check .`（如涉及 UI）
- [ ] `dotnet build -c Release`
- [ ] `dotnet test`（含 Headless/黄金截图）
- [ ] AOT 发布/冒烟（如涉及发布路径）
- [ ] 性能门禁/基准（如涉及热路径）
- [ ] 文档/验收表已同步

## 风险与回滚

<!-- 权限/兼容性/性能/数据影响；如何回滚 -->

## 检查清单

- [ ] 未提交 `docs/argus-teardown-and-strategy.md`、`docs/wintask-ultimate-analysis.md`
- [ ] 未提交密钥/签名/个人数据/未脱敏日志
- [ ] 未引入未登记的运行时依赖或反射/动态代码
- [ ] 未修改 AwAUI 源码；未混用 Shadcn/Fluent/其他UI风格
- [ ] 未删测试/弱化断言/压制警告
- [ ] 涉及安全边界变更已按 `docs/wintask-security-ipc-design.md` 更新文档与测试
