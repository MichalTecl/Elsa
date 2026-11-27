IF EXISTS(SELECT TOP 1 1 FROM sys.objects WHERE name = 'GetBulkProductionCandidates' AND type = 'P')
	DROP PROCEDURE GetBulkProductionCandidates;

GO

CREATE PROCEDURE GetBulkProductionCandidates(@projectId INT, @recipeName NVARCHAR(100))
AS
BEGIN
	WITH rcp
	AS
	(
		SELECT r.Id RecipeId,
		       r.VisibleForUserRole RequiredUserRole,
		       rc.MaterialId SourceMaterialId,
		       rc.Amount ComponentAmount,
		       rc.UnitId ComponentUnitId,
		       r.ProducedMaterialId TargetMaterialId,
		       r.RecipeProducedAmount,
		       r.ProducedAmountUnitId
		  FROM Recipe r
		  JOIN RecipeComponent rc ON (r.Id = rc.RecipeId AND rc.IsTransformationInput = 1)
		 WHERE r.ProjectId = @projectId
		   AND r.DeleteUserId IS NULL
		   AND r.AllowOneClickProduction = 1
		   AND r.RecipeName = @recipeName
		   AND (SELECT COUNT(*)
		          FROM RecipeComponent x
		         WHERE x.RecipeId = r.Id
		           AND x.IsTransformationInput = 1) = 1
	),
	candidates
	AS
	(
		SELECT r.RecipeId,
		       r.RequiredUserRole,
		       sm.Id SourceMaterialId,
		       sm.Name SourceMaterialName,
		       tm.Id TargetMaterialId,
		       tm.Name TargetMaterialName,
		       sb.BatchNumber,
		       pu.Symbol UnitSymbol,
		       pu.IntegerOnly,
		       SUM(dbo.ConvertToUnit(@projectId, sbam.Available, sbam.UnitId, r.ComponentUnitId) / r.ComponentAmount * r.RecipeProducedAmount) ProducibleAmount
		  FROM rcp r
		  JOIN Material sm ON (r.SourceMaterialId = sm.Id)
		  JOIN Material tm ON (r.TargetMaterialId = tm.Id)
		  JOIN MaterialUnit pu ON (r.ProducedAmountUnitId = pu.Id)
		  JOIN vwBatchAvailableAmount sbam ON (sbam.MaterialId = sm.Id)
		  JOIN MaterialBatch sb ON (sbam.BatchId = sb.Id)
		 WHERE sbam.Available > 0
		   AND sb.ProjectId = @projectId
		 GROUP BY r.RecipeId,
		       r.RequiredUserRole,
		       sm.Id,
		       sm.Name,
		       tm.Id,
		       tm.Name,
		       sb.BatchNumber,
		       pu.Symbol,
		       pu.IntegerOnly
	)
	SELECT c.RecipeId,
	       c.RequiredUserRole,
	       c.SourceMaterialId,
	       c.SourceMaterialName,
	       c.TargetMaterialId,
	       c.TargetMaterialName,
	       c.BatchNumber,
	       c.UnitSymbol,
	       c.IntegerOnly,
	       c.ProducibleAmount,
	       cd.LastCreated
	  FROM candidates c
	  JOIN (SELECT b.BatchNumber, b.MaterialId, MAX(b.Created) LastCreated
	          FROM MaterialBatch b
	         WHERE b.ProjectId = @projectId
	         GROUP BY b.BatchNumber, b.MaterialId) cd ON (c.SourceMaterialId = cd.MaterialId AND c.BatchNumber = cd.BatchNumber)
	 WHERE c.ProducibleAmount > 0
	 ORDER BY cd.LastCreated DESC, c.SourceMaterialName;
END
