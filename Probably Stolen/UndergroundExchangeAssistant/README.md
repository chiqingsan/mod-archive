# 地下交易材料单

适用于 Probably Stolen 1.0.1.5。解锁黑市兑换后，点击垃圾桶正面的材料单即可查看所需材料、交易奖励和桶内进度。单件或框选拖动经过纸条时，仍可向垃圾桶放入物品。

- 点击「补齐材料」只投放缺少的数量。奖励由夜间清洁服务结算。
- 检索玩家库存及自有容器，跳过机器内部、顾客物品和已售物品。优先使用耗尽的滤芯和损坏的模组。
- 投放前按实时库存和垃圾桶空间规划，遵循常驻与促销交易的结算顺序。投放后再次核对，失败时尝试逆序归还。
- 非空走私者暗格需要确认。确认时重新检查交易，如果可能损失的物品数量已变化，会重新显示提示。

`package` 包含 DLL、manifest.xml 和 Steam 创意工坊封面。模组权限声明为空。

## 构建和验证

```powershell
.\Build-Package.ps1
dotnet run --project ../UndergroundExchangeAssistant.Tests/UndergroundExchangeAssistant.Tests.csproj -c Release
```

控制台回归覆盖材料规划、投放失败回滚和纸条命中规则。原生界面、箱内落点和跨夜结算应在游戏内验收。
