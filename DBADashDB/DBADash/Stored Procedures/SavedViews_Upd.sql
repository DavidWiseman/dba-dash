CREATE PROC DBADash.SavedViews_Upd(
	@UserID INT,
	@Name NVARCHAR(50),
	@ViewType TINYINT,
	@SavedObject NVARCHAR(MAX)
)
AS
/* The views for everyone belong to user -1.  The apps check this too, but the user is whatever they pass.  IS_ROLEMEMBER is NULL if there is no such role */
IF @UserID = -1 AND ISNULL(IS_ROLEMEMBER('ManageGlobalViews'),0) = 0 AND ISNULL(IS_ROLEMEMBER('db_owner'),0) = 0
BEGIN
	;THROW 50000, 'You don''t have permission to change the views for everyone.', 1;
END
IF EXISTS(	SELECT 1 
			FROM DBADash.SavedViews
			WHERE UserID = @UserID 
			AND Name = @Name 
			AND ViewType = @ViewType
		)
BEGIN
	UPDATE DBADash.SavedViews
		SET SavedObject = @SavedObject,
		ModifiedDate = GETUTCDATE()
	WHERE UserID = @UserID
	AND ViewType = @ViewType
	AND Name = @Name
END
ELSE
BEGIN
	INSERT INTO DBADash.SavedViews(
			UserID,
			Name,
			ViewType,
			SavedObject
	)
	VALUES(	@UserID,
			@Name,
			@ViewType,
			@SavedObject
			)
END