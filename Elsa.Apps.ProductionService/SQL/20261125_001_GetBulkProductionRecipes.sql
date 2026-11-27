IF EXISTS(SELECT TOP 1 1 FROM sys.objects WHERE name = 'GetBulkProductionRecipes' AND type = 'P')
	DROP PROCEDURE GetBulkProductionRecipes;

GO

CREATE PROCEDURE GetBulkProductionRecipes(@projectId INT)
AS
BEGIN
	-- Receptury vhodne pro hromadnou vyrobu: aktivni, s povolenou vyrobou jednim kliknutim
	-- a s prave jednou slozkou oznacenou jako IsTransformationInput.
	-- Filtrovani podle uzivatelskych roli (VisibleForUserRole) se dela v aplikaci.
	SELECT r.Id RecipeId,
	       r.RecipeName
	  FROM Recipe r
	 WHERE r.ProjectId = @projectId
	   AND r.DeleteUserId IS NULL
	   AND r.AllowOneClickProduction = 1
	   AND (SELECT COUNT(*)
	          FROM RecipeComponent x
	         WHERE x.RecipeId = r.Id
	           AND x.IsTransformationInput = 1) = 1;
END
