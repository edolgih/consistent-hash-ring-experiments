namespace ConsistentHashRing;

public interface INodeKeySelector<TNode>
{
	string GetNodeKey(TNode node);
}