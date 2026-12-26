UnionFramework.Modules.Register("union_economy", {
	version = "0.1.0",
	apiVersion = UnionFramework.API_VERSION,
	dependencies = { "union_framework" },
})

UnionFramework.Economy = UnionFramework.Economy or {}

UnionFramework.Modules.Initialize("union_economy", "shared", function()
	UnionFramework.Log.Info("economy", "shared module ready; economy contracts are not implemented yet")
end)
