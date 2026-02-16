namespace ConsistentHashRing;

public interface IHash32
{
	uint Hash(string value);
}