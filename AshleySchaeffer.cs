using SPTarkov.DI.Annotations;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Cloners;
using System.Reflection;
using Path = System.IO.Path;

// Original code created by turbodestroyer:
// https://github.com/turbodestroyer1337/spt_couturier

namespace AshleySchaeffer;

public record ModMetadata : IModMetadata {
    public string ModGuid { get; init; } = "com.ashleyschaefferbmw.ashlyschaefferadditionalgearandclothing";
    public string Name { get; init; } = "Additional Gear And Clothing";
    public string Author { get; init; } = "AshleySchaefferBMW";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("4.0.2");
    public SemanticVersioning.Range SptVersion { get; init; } = new("~4.1.0");
    public bool HasPrepatcher { get; init; } = false;
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; }
    public string License { get; init; } = "MIT";
}

[Injectable(TypePriority = OnLoadOrder.Preload + 1)]
public class AshleySchaeffer(ModHelper modHelper, ISptLogger<AshleySchaeffer> logger, ImageRouter imageRouter, TraderConfig traderConfig, RagfairConfig ragfairConfig, WeatherConfig weatherConfig, TimeUtil timeUtil, ICloner cloner, BotTable botTable, GlobalTable globalTable, TemplateTable templateTable, TradersTable tradersTable, LocaleTable localeTable) : IOnLoad {
    private readonly TraderConfig _traderConfig = traderConfig;
    private readonly RagfairConfig _ragfairConfig = ragfairConfig;
    private readonly WeatherConfig _weatherConfig = weatherConfig;
    private ModConfig config;
    private TraderBase traderBase;
    private Dictionary<string, Dictionary<string, LocaleContent>> locales = new Dictionary<string, Dictionary<string, LocaleContent>>();
    private Dictionary<string, SPTarkov.Server.Core.Utils.Json.LazyLoad<GlobalLocaleDictionary>> globalLocales;
    private int currentSeason = -1;

    public Task OnLoadAsync(CancellationToken cancellationToken) {
        var pathToMod = modHelper.GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly());
        var customItemData = modHelper.GetJsonDataFromFile<CustomItemData>(pathToMod, "db/items/itemData.json");
        traderBase = modHelper.GetJsonDataFromFile<TraderBase>(pathToMod, "db/base.json");
        config = modHelper.GetJsonDataFromFile<ModConfig>(pathToMod, "config.json");
        var fleaPresets = modHelper.GetJsonDataFromFile<Dictionary<MongoId, Preset>>(pathToMod, "db/items/fleaPresets.json");
        var fleaPrices = modHelper.GetJsonDataFromFile<Dictionary<MongoId, double>>(pathToMod, "db/items/prices.json");

        // scan folder with locales, add each one to 'locales' variable
        var localesPath = Path.Combine(pathToMod, "db/locales");
        var localeFiles = Directory.GetFiles(localesPath, "*.json");
        foreach (var localeFile in localeFiles) {
            cancellationToken.ThrowIfCancellationRequested();
            var localeName = Path.GetFileNameWithoutExtension(localeFile);
            var localeData = modHelper.GetJsonDataFromFile<Dictionary<string, LocaleContent>>(localesPath, Path.GetFileName(localeFile));
            locales.Add(localeName, localeData);
        }
        globalLocales = localeTable.Global;
        foreach (var (id, preset) in fleaPresets) {
            cancellationToken.ThrowIfCancellationRequested();
            if (!globalTable.ItemPresets.ContainsKey(id)) {
                globalTable.ItemPresets.Add(id, preset);
            }
        }

        currentSeason = GetCurrentSeason();

        // if the trader is enabled, then init him and the clothing service
        if (config.traderEnabled) {
            var MY_ID = traderBase.Id;

            var traderImagePath = Path.Combine(pathToMod, "res/ashleyschaeffer.jpg");
            imageRouter.AddRoute(traderBase.Avatar.Replace(".jpg", ""), traderImagePath);
            SetTraderUpdateTime(_traderConfig, traderBase, timeUtil.GetHoursAsSeconds(1), timeUtil.GetHoursAsSeconds(2));
            _ragfairConfig.Traders.TryAdd((MongoId)MY_ID, true);
            AddTraderWithEmptyAssortToDb(traderBase);
            AddTraderToLocales(traderBase, "AshleySchaeffer", "Ashley Schaeffer");
        }

        var suits = new List<Suit>();
        var clothingIds = new Dictionary<string, Dictionary<string, List<MongoId>>> {
            ["Bear"] = new Dictionary<string, List<MongoId>> {
                ["Tops"] = new List<MongoId>(),
                ["Bottoms"] = new List<MongoId>()
            },
            ["Usec"] = new Dictionary<string, List<MongoId>> {
                ["Tops"] = new List<MongoId>(),
                ["Bottoms"] = new List<MongoId>()
            }
        };
        var gearCount = 0;

        // gear
        if (customItemData.Gear != null) {
            foreach (var (key, gearItem) in customItemData.Gear) {
                cancellationToken.ThrowIfCancellationRequested();
                if (!gearItem.enabled) continue;
                gearCount++;
                // add item to db
                AddGearItem(gearItem);
                // add locales
                foreach (var (localeKey, localeKvP) in globalLocales) {
                    localeKvP.AddTransformer(lazyloadedLocaleData => {
                        LocaleContent localLocaleObj;
                        if (locales.TryGetValue(localeKey, out var localeDict) && localeDict.TryGetValue(gearItem.name, out var foundLocale)) {
                            localLocaleObj = foundLocale;
                        }
                        else {
                            localLocaleObj = new LocaleContent
                            {
                                Name = gearItem.name ?? "Unknown",
                                ShortName = gearItem.name ?? "Unknown",
                                Description = "No description available."
                            };
                        }
                        lazyloadedLocaleData.Add($"{gearItem.id} Name", localLocaleObj.Name ?? gearItem.name ?? "Unknown");
                        lazyloadedLocaleData.Add($"{gearItem.id} ShortName", localLocaleObj.ShortName ?? gearItem.name ?? "Unknown");
                        lazyloadedLocaleData.Add($"{gearItem.id} Description", localLocaleObj.Description ?? "No description available.");
                        return lazyloadedLocaleData;
                    });
                }
                // add gear to bots
                if (config.botsUseGear && (gearItem.season == null || currentSeason == -1 || gearItem.season.Contains(currentSeason))) {
                    foreach (var (botTypeKey, botType) in botTable.Types) {
                        if ((!botTypeKey.Equals("usec") && !botTypeKey.Equals("bear")) || !config.pmcsUseFactionedGearOnly || (gearItem.side != null && botTypeKey.Equals(gearItem.side))) {
                            foreach (var inventoryT in new[] { EquipmentSlots.ArmorVest, EquipmentSlots.TacticalVest, EquipmentSlots.Backpack, EquipmentSlots.Headwear, EquipmentSlots.FaceCover })
                            {
                                if (botType.BotInventory.Equipment != null && botType.BotInventory.Equipment.TryGetValue(inventoryT, out var equipmentDict) && equipmentDict.ContainsKey(gearItem.BaseItemID))
                                {
                                    var chance = Math.Max(1, (int)Math.Round(equipmentDict[gearItem.BaseItemID]));
                                    equipmentDict[gearItem.id] = chance;
                                    if (botType.BotInventory.Mods != null && botType.BotInventory.Mods.TryGetValue(gearItem.BaseItemID, out var modChance))
                                    {
                                        botType.BotInventory.Mods[gearItem.id] = modChance;
                                    }
                                }
                            }
                        }
                    }
                }
                // set flea prices
                if (config.sellGearOnFlea) {
                    // check if gearItem.id is in fleaPrices
                    if (fleaPrices.TryGetValue(gearItem.id, out var price)) {
                        templateTable.Prices[gearItem.id] = price;
                    }
                }
            }
        }
        else {
            logger.Warning("No gear items found in itemData.json");
        }

        // bottoms
        if (customItemData.Bottoms != null) {
            foreach (var (key, bottomItem) in customItemData.Bottoms) {
                cancellationToken.ThrowIfCancellationRequested();
                if (bottomItem.enabled == true) {
                    var suit = AddBottomItem(bottomItem, config.traderEnabled);
                    suits.Add(suit);

                    if (bottomItem.season == null || currentSeason == -1 || bottomItem.season.Contains(currentSeason)) {
                        if (bottomItem.Side != null && bottomItem.Side.Any()) {
                            foreach (var side in bottomItem.Side)
                            {
                                clothingIds[side]["Bottoms"].Add(bottomItem.id);
                            }
                        }
                        else {
                            clothingIds["Bear"]["Bottoms"].Add(bottomItem.id);
                            clothingIds["Usec"]["Bottoms"].Add(bottomItem.id);
                        }
                    }
                }
            }
        }

        // tops
        if (customItemData?.Tops != null) {
            foreach (var (key, topItem) in customItemData.Tops) {
                cancellationToken.ThrowIfCancellationRequested();
                if (topItem.enabled == true) {
                    var suit = AddTopItem(topItem, config.traderEnabled);
                    suits.Add(suit);

                    if (topItem.season == null || currentSeason == -1 || topItem.season.Contains(currentSeason)) {
                        if (topItem.Side != null && topItem.Side.Any()) {
                            foreach (var side in topItem.Side)
                            {
                                clothingIds[side]["Tops"].Add(topItem.id);
                            }
                        }
                        else {
                            clothingIds["Bear"]["Tops"].Add(topItem.id);
                            clothingIds["Usec"]["Tops"].Add(topItem.id);
                        }
                    }
                }
            }
        }

        if (config.unlockOthersFactionsClothing) {
            foreach (var (customizationKey, customizationValue) in templateTable.Customization) {
                if (customizationValue.Properties?.Side != null &&
                    customizationValue.Properties.Side.Count == 1 &&
                    (customizationValue.Properties.Feet != null || customizationValue.Properties.Hands != null) &&
                    (customizationValue.Properties.Side[0] == "Usec" || customizationValue.Properties.Side[0] == "Bear")) {
                    customizationValue.Properties.Side = new List<string> { "Bear", "Usec" };
                }
            }
        }

        if (config.botsUseClothing && botTable.Types.ContainsKey("usec") && botTable.Types.ContainsKey("bear")) {
            var usecBot = botTable.Types["usec"];
            var bearBot = botTable.Types["bear"];

            var usecBottomsMaxCount = usecBot.BotAppearance.Feet.Count / 2;
            var bearBottomsMaxCount = bearBot.BotAppearance.Feet.Count / 2;
            var usecTopsMaxCount = usecBot.BotAppearance.Body.Count / 2;
            var bearTopsMaxCount = bearBot.BotAppearance.Body.Count / 2;

            var rfBottomsUsec = RandomSample(clothingIds["Usec"]["Bottoms"], usecBottomsMaxCount);
            var rfBottomsBear = RandomSample(clothingIds["Bear"]["Bottoms"], bearBottomsMaxCount);
            var rfTopsUsec = RandomSample(clothingIds["Usec"]["Tops"], usecTopsMaxCount);
            var rfTopsBear = RandomSample(clothingIds["Bear"]["Tops"], bearTopsMaxCount);

            foreach (var bId in rfBottomsUsec) {
                if (!usecBot.BotAppearance.Feet.ContainsKey(bId)) usecBot.BotAppearance.Feet.Add(bId, 1);
            }
            foreach (var bId in rfTopsUsec) {
                if (!usecBot.BotAppearance.Body.ContainsKey(bId)) usecBot.BotAppearance.Body.Add(bId, 1);
            }
            foreach (var bId in rfBottomsBear) {
                if (!bearBot.BotAppearance.Feet.ContainsKey(bId)) bearBot.BotAppearance.Feet.Add(bId, 1);
            }
            foreach (var bId in rfTopsBear) {
                if (!bearBot.BotAppearance.Body.ContainsKey(bId)) bearBot.BotAppearance.Body.Add(bId, 1);
            }
        }

        // add suits assort to the trader if it's enabled
        if (config.traderEnabled) {
            var assort = modHelper.GetJsonDataFromFile<TraderAssort>(pathToMod, "db/assort.json");
            OverwriteTraderAssort(traderBase.Id, assort);
            var traderToEdit = tradersTable[traderBase.Id];
            if (traderToEdit != null) {
                if (traderToEdit.Suits == null) {
                    traderToEdit.Suits = new List<Suit>();
                }
                foreach (var suit in suits) {
                    traderToEdit.Suits.Add(suit);
                }
            }
        }
        else {
            var ragmanId = (MongoId)"5ac3b934156ae10c4430e83c";
            if (tradersTable.ContainsKey(ragmanId)) {
                var ragman = tradersTable[ragmanId];
                if (ragman.Suits == null) {
                    ragman.Suits = new List<Suit>();
                }
                foreach (var suit in suits) {
                    suit.Tid = ragmanId;
                    ragman.Suits.Add(suit);
                }
                logger.Info($"[AshleySchaeffer] Added {suits.Count} suits to Ragman");
            }
        }


        return Task.CompletedTask;
    }

    public void SetTraderUpdateTime(TraderConfig traderConfig, TraderBase baseJson, int refreshTimeSecondsMin, int refreshTimeSecondsMax) {
        // Add refresh time in seconds to config
        var traderRefreshRecord = new UpdateTime { TraderId = baseJson.Id, Seconds = new MinMax<int>(refreshTimeSecondsMin, refreshTimeSecondsMax) };
        traderConfig.UpdateTime.Add(traderRefreshRecord);
    }

    public void AddTraderWithEmptyAssortToDb(TraderBase traderDetailsToAdd) {
        var emptyTraderItemAssortObject = new TraderAssort {
            Items = [],
            BarterScheme = new Dictionary<MongoId, List<List<BarterScheme>>>(),
            LoyalLevelItems = new Dictionary<MongoId, int>()
        };

        // Create trader data ready to add to database
        var traderDataToAdd = new Trader {
            Assort = emptyTraderItemAssortObject,
            Base = cloner.Clone(traderDetailsToAdd),
            QuestAssort = new() {
                    { "started", new() },
                    { "success", new() },
                    { "fail", new() }
                },
            Dialogue = []
        };

        if (!tradersTable.TryAdd(traderDetailsToAdd.Id, traderDataToAdd)) {
        }
    }

    public void AddTraderToLocales(TraderBase baseJson, string firstName, string description) {
        // For each language, add locale for the new trader
        var locales = localeTable.Global;
        var newTraderId = baseJson.Id;
        var fullName = baseJson.Name;
        var nickName = baseJson.Nickname;
        var location = baseJson.Location;

        foreach (var (localeKey, localeKvP) in locales) {
            // We have to add a transformer here, because locales are lazy loaded due to them taking up huge space in memory
            // The transformer will make sure that each time the locales are requested, the ones added below are included
            localeKvP.AddTransformer(lazyloadedLocaleData => {
                lazyloadedLocaleData.Add($"{newTraderId} FullName", fullName);
                lazyloadedLocaleData.Add($"{newTraderId} FirstName", firstName);
                lazyloadedLocaleData.Add($"{newTraderId} Nickname", nickName);
                lazyloadedLocaleData.Add($"{newTraderId} Location", location);
                lazyloadedLocaleData.Add($"{newTraderId} Description", description);
                return lazyloadedLocaleData;
            });
        }
    }

    public void OverwriteTraderAssort(string traderId, TraderAssort newAssorts) {
        if (!tradersTable.TryGetValue(traderId, out var traderToEdit)) {
            logger.Warning($"Unable to update assorts for trader: {traderId}, they couldn't be found on the server");

            return;
        }
        traderToEdit.Assort = newAssorts;
    }

    private void AddGearItem(GearItem gearItem) {
        // take BaseItemID, copy item from db with this id, change its data and add it to database
        var dbItems = templateTable.Items;
        var baseItemID = gearItem.BaseItemID;
        var item = cloner.Clone(dbItems[baseItemID]);
        item.Id = gearItem.id;
        item.Name = gearItem.name;
        if (config.allGearAvailableOnFlea && config.sellGearOnFlea) {
            item.Properties.CanSellOnRagfair = true;
            item.Properties.CanRequireOnRagfair = true;
        }
        else if (!config.sellGearOnFlea) {
            item.Properties.CanSellOnRagfair = false;
            item.Properties.CanRequireOnRagfair = false;
        }
        item.Properties.Prefab.Path = gearItem.BundlePath;
        dbItems[gearItem.id] = item;
        if (gearItem.needsFilterUpdate == true) UpdateFilters(gearItem.id, baseItemID);
        // handbook, flea, filters
        var handbookItem = cloner.Clone(templateTable.Handbook.Items.Find(i => i.Id == baseItemID));
        handbookItem.Id = gearItem.id;
        templateTable.Handbook.Items.Add(handbookItem);
    }

    private Suit AddBottomItem(ClothingItem clothingItem, bool trader_enabled) {
        var trader_id = trader_enabled ? (MongoId)traderBase.Id : (MongoId)"5ac3b934156ae10c4430e83c";
        // add bottom
        var newBottom = cloner.Clone(templateTable.Customization["5cc085bb14c02e000e67a5c5"]);
        newBottom.Id = clothingItem.id;
        newBottom.Name = clothingItem.name;
        newBottom.Properties.Prefab = new Dictionary<string, string> { { "Path", clothingItem.BundlePath }, { "rcid", "" } };
        templateTable.Customization.Add(clothingItem.id, newBottom);
        // add suite
        var newSuite = cloner.Clone(templateTable.Customization["5cd946231388ce000d572fe3"]);
        newSuite.Id = clothingItem.SuiteId;
        newSuite.Name = $"{clothingItem.name}_suite".ToLower();
        newSuite.Properties.Feet = clothingItem.id;
        if (clothingItem.Side != null && clothingItem.Side.Any()) newSuite.Properties.Side = clothingItem.Side; else newSuite.Properties.Side = new List<string> { "Usec", "Bear" };
        templateTable.Customization.Add(clothingItem.SuiteId, newSuite);
        // add suite to the trader
        var newSuitTraderObject = new Suit();
        newSuitTraderObject.Id = clothingItem.id;
        newSuitTraderObject.Tid = trader_id;
        newSuitTraderObject.SuiteId = clothingItem.SuiteId;
        newSuitTraderObject.IsActive = true;
        newSuitTraderObject.IsHiddenInPVE = false;
        newSuitTraderObject.ExternalObtain = false;
        newSuitTraderObject.InternalObtain = true;
        newSuitTraderObject.Requirements = new() {
            LoyaltyLevel = clothingItem.LoyaltyLevel,
            ProfileLevel = clothingItem.ProfileLevel,
            Standing = clothingItem.Standing,
            SkillRequirements = [],
            QuestRequirements = [],
            AchievementRequirements = [],
            ItemRequirements = new List<ItemRequirement> {
                new ItemRequirement {
                    Count = clothingItem.Price,
                    Tpl = (MongoId)"5449016a4bdc2d6f028b456f",
                    OnlyFunctional = true
                }
            },
            RequiredTid = trader_id
        };
        // locales
        foreach (var (localeKey, localeKvP) in globalLocales) {
            localeKvP.AddTransformer(lazyloadedLocaleData => {
                lazyloadedLocaleData.Add($"{clothingItem.SuiteId} Name", clothingItem.displayName ?? "Unknown");
                lazyloadedLocaleData.Add($"{clothingItem.SuiteId} ShortName", "AshleySchaeffer's bottom");
                lazyloadedLocaleData.Add($"{clothingItem.SuiteId} Description", "AshleySchaeffer's bottom");
                return lazyloadedLocaleData;
            });
        }
        return newSuitTraderObject;
    }

    private Suit AddTopItem(ClothingItemTop clothingItem, bool trader_enabled) {
        var trader_id = trader_enabled ? traderBase.Id : (MongoId)"5ac3b934156ae10c4430e83c";
        // add top
        var newTop = cloner.Clone(templateTable.Customization["5d28adcb86f77429242fc893"]);
        newTop.Id = clothingItem.id;
        newTop.Name = clothingItem.name;
        newTop.Properties.Prefab = clothingItem.BundlePath;
        newTop.Properties.Prefab = new Dictionary<string, string> { { "Path", clothingItem.BundlePath }, { "rcid", "" } };
        templateTable.Customization.Add(clothingItem.id, newTop);
        // add hands
        if (clothingItem.BundlePath?.Length > 0 && clothingItem.HandsId != clothingItem.HandsBaseID) {
            var newHands = cloner.Clone(templateTable.Customization[clothingItem.HandsBaseID]);
            newHands.Id = clothingItem.HandsId;
            newHands.Name = clothingItem.HandsId.ToString();
            newHands.Properties.Prefab = new Dictionary<string, string> { { "Path", clothingItem.HandsBundlePath }, { "rcid", "" } };
            // check if clothingItem.HandsId already exists in db, if not, add it
            if (!templateTable.Customization.ContainsKey(clothingItem.HandsId)) {
                templateTable.Customization.Add(clothingItem.HandsId, newHands);
            }

        }
        // add suite
        var newSuite = cloner.Clone(templateTable.Customization["5d1f623e86f7744bce0ef705"]);
        newSuite.Id = clothingItem.SuiteId;
        newSuite.Name = $"{clothingItem.name}_suite".ToLower();
        newSuite.Properties.Body = clothingItem.id;

        if (clothingItem.HandsBundlePath != null) newSuite.Properties.Hands = clothingItem.HandsId;
        else newSuite.Properties.Hands = clothingItem.HandsBaseID;

        if (clothingItem.Side != null && clothingItem.Side.Any()) newSuite.Properties.Side = clothingItem.Side; else newSuite.Properties.Side = new List<string> { "Usec", "Bear" };
        templateTable.Customization.Add(clothingItem.SuiteId, newSuite);

        // trader obj
        var newSuitTraderObject2 = cloner.Clone(tradersTable["5ac3b934156ae10c4430e83c"].Suits.Find(s => s.Id == (MongoId)"5d1f65e586f7744bce0ef714"));
        newSuitTraderObject2.Id = clothingItem.id;
        newSuitTraderObject2.ExtensionData["tid"] = trader_id;
        newSuitTraderObject2.SuiteId = clothingItem.SuiteId;
        newSuitTraderObject2.IsActive = true;
        newSuitTraderObject2.IsHiddenInPVE = false;
        newSuitTraderObject2.ExternalObtain = false;
        newSuitTraderObject2.InternalObtain = true;
        newSuitTraderObject2.Requirements = new() {
            LoyaltyLevel = clothingItem.LoyaltyLevel,
            ProfileLevel = clothingItem.ProfileLevel,
            Standing = clothingItem.Standing,
            SkillRequirements = [],
            QuestRequirements = [],
            AchievementRequirements = [],
            ItemRequirements = new List<ItemRequirement> {
                new ItemRequirement {
                    Count = clothingItem.Price,
                    Tpl = (MongoId)"5449016a4bdc2d6f028b456f",
                    OnlyFunctional = true
                }
            },
            RequiredTid = trader_id
        };

        // locales
        foreach (var (localeKey, localeKvP) in globalLocales) {
            localeKvP.AddTransformer(lazyloadedLocaleData => {
                lazyloadedLocaleData.Add($"{clothingItem.SuiteId} Name", clothingItem.displayName ?? "Unknown");
                lazyloadedLocaleData.Add($"{clothingItem.SuiteId} ShortName", "AshleySchaeffer's top");
                lazyloadedLocaleData.Add($"{clothingItem.SuiteId} Description", "AshleySchaeffer's top");
                return lazyloadedLocaleData;
            });
        }

        return newSuitTraderObject2;
    }

    private void UpdateFilters(MongoId itemId, MongoId baseItemID) {
        foreach (var item in templateTable.Items.Values) {
            if (item.Properties == null) continue;
            var itemConflictId = item.Properties.ConflictingItems;
            if (itemConflictId != null) {
                if (itemConflictId.Contains(baseItemID)) {
                    itemConflictId.Add(itemId);
                }
            }
            if (item.Properties.Slots == null) continue;
            foreach (var slot in item.Properties.Slots) {
                if (slot.Properties == null) continue;
                var filters = slot.Properties.Filters;
                if (filters != null && filters.Any()) {
                    var slotsId = filters.First().Filter;
                    if (slotsId != null) {
                        if (slotsId.Contains(baseItemID)) {
                            slotsId.Add(itemId);
                        }
                    }
                }
            }
        }
    }

    private List<T> RandomSample<T>(List<T> arr, int N) {
        if (N <= 0) return new List<T>();
        if (arr.Count <= N) return new List<T>(arr);

        var copy = new List<T>(arr);
        var random = new Random();

        for (int i = 0; i < N; i++) {
            int j = i + random.Next(copy.Count - i);
            (copy[i], copy[j]) = (copy[j], copy[i]);
        }

        return copy.Take(N).ToList();
    }

    private int GetCurrentSeason(DateTime? date = null) {
        var currentDate = date ?? DateTime.Now;

        if (_weatherConfig.OverrideSeason.HasValue) {
            return (int)_weatherConfig.OverrideSeason.Value;
        }

        var seasonDates = _weatherConfig.SeasonDates;
        if (seasonDates == null || !seasonDates.Any()) {
            return -1;
        }

        var md = currentDate.Month * 100 + currentDate.Day;

        foreach (var s in seasonDates) {
            var start = s.StartMonth.GetValueOrDefault() * 100 + s.StartDay.GetValueOrDefault();
            var end = s.EndMonth.GetValueOrDefault() * 100 + s.EndDay.GetValueOrDefault();
            var wraps = end < start;
            var inRange = wraps ? (md >= start || md <= end) : (md >= start && md <= end);

            if (inRange) {
                return (int)s.SeasonType.GetValueOrDefault();
            }
        }

        return -1;
    }
}

public class ModConfig {
    public bool sellGearOnFlea { get; set; }
    public bool allGearAvailableOnFlea { get; set; }
    public bool traderEnabled { get; set; }
    public bool botsUseGear { get; set; }
    public bool pmcsUseFactionedGearOnly { get; set; }
    public bool botsUseClothing { get; set; }
    public bool unlockOthersFactionsClothing { get; set; }
}

public class GearItem {
    public MongoId BaseItemID { get; set; }
    public string BundlePath { get; set; }
    public MongoId id { get; set; }
    public string name { get; set; }
    public bool enabled { get; set; }
    public string? side { get; set; }
    public List<int>? season { get; set; }
    public bool? needsFilterUpdate { get; set; }
}

public class ClothingItem {
    public string name { get; set; }
    public string displayName { get; set; }
    public MongoId id { get; set; }
    public MongoId SuiteId { get; set; }
    public string BundlePath { get; set; }
    public int LoyaltyLevel { get; set; }
    public int ProfileLevel { get; set; }
    public float Standing { get; set; }
    public int Price { get; set; }
    public bool? enabled { get; set; }
    public List<int>? season { get; set; }
    public List<string>? Side { get; set; }
}

// inherit from ClothingItem
public class ClothingItemTop : ClothingItem {
    public MongoId HandsId { get; set; }
    public MongoId HandsBaseID { get; set; }
    public string? HandsBundlePath { get; set; }
}

public class CustomItemData {
    public Dictionary<string, GearItem> Gear { get; set; }
    public Dictionary<string, ClothingItemTop> Tops { get; set; }
    public Dictionary<string, ClothingItem> Bottoms { get; set; }
}

public class LocaleContent {
    public string Name { get; set; }
    public string ShortName { get; set; }
    public string Description { get; set; }
}
